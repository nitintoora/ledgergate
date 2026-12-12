using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace Ledgergate.Tools.MockAzureOpenAI;

/// <summary>One request as the mock saw it, so tests can check what Ledgergate forwarded.</summary>
public sealed record ReceivedRequest(string Method, string Path, IReadOnlyDictionary<string, string> Headers, string Body);

/// <summary>Everything the mock has received since it started.</summary>
public sealed class RequestLog
{
    private readonly ConcurrentQueue<ReceivedRequest> _requests = new();

    public IReadOnlyList<ReceivedRequest> All => [.. _requests];

    public ReceivedRequest Last => _requests.LastOrDefault() ?? throw new InvalidOperationException("no requests received");

    private int _cancelled;

    /// <summary>How many streaming responses stopped because the caller (Ledgergate) went away.</summary>
    public int CancelledStreams => Volatile.Read(ref _cancelled);

    public void Add(ReceivedRequest request) => _requests.Enqueue(request);

    public void MarkCancelled() => Interlocked.Increment(ref _cancelled);

    public void Clear()
    {
        _requests.Clear();
        Interlocked.Exchange(ref _cancelled, 0);
    }
}

/// <summary>
/// A small stand-in for the Azure OpenAI v1 API (https://RESOURCE.openai.azure.com/openai/v1/...).
/// It answers with fixed content and fixed token counts, so tests and the demo can run without Azure.
/// Special model names change its behaviour:
/// "trigger-429" and "trigger-500" return those errors;
/// "slow-stream" waits 300 ms between streamed chunks;
/// "endless-stream" keeps streaming (for up to a minute) until the caller disconnects.
/// </summary>
public static class MockAzureOpenAIServer
{
    public const string ReplyText = "Hello from the mock Azure OpenAI.";
    public const int PromptTokens = 12;
    public const int CompletionTokens = 5;

    public static WebApplication Build(string[] args, string apiKey)
    {
        var builder = WebApplication.CreateSlimBuilder(args);
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton<RequestLog>();

        var app = builder.Build();
        var log = app.Services.GetRequiredService<RequestLog>();

        app.Use(async (context, next) =>
        {
            context.Request.EnableBuffering();
            using var reader = new StreamReader(context.Request.Body, leaveOpen: true);
            var body = await reader.ReadToEndAsync(context.RequestAborted);
            context.Request.Body.Position = 0;

            log.Add(new ReceivedRequest(
                context.Request.Method,
                context.Request.Path + context.Request.QueryString,
                context.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase),
                body));

            if (context.Request.Headers["api-key"] != apiKey)
            {
                await WriteError(context, StatusCodes.Status401Unauthorized, "401",
                    "Access denied due to invalid subscription key or wrong API endpoint.");
                return;
            }

            await next(context);
        });

        app.MapPost("/openai/v1/chat/completions", (HttpContext context) => ChatCompletions(context, log));
        app.MapPost("/openai/v1/responses", Responses);
        app.MapGet("/openai/v1/responses/{id}", (string id) => Results.Json(ResponseObject(id, "gpt-4o-mini")));
        app.MapPost("/openai/v1/embeddings", Embeddings);

        return app;
    }

    /// <summary>Starts the mock on a free local port and returns its base address, for tests.</summary>
    public static async Task<(WebApplication App, Uri BaseAddress)> StartAsync(string apiKey)
    {
        var app = Build(["--urls", "http://127.0.0.1:0"], apiKey);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        return (app, new Uri(address + "/"));
    }

    private static async Task ChatCompletions(HttpContext context, RequestLog log)
    {
        var request = await JsonNode.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
        var model = request?["model"]?.GetValue<string>() ?? "unknown";

        if (await TriggeredError(context, model))
        {
            return;
        }

        if (request?["stream"]?.GetValue<bool>() == true)
        {
            var includeUsage = request["stream_options"]?["include_usage"]?.GetValue<bool>() == true;
            await StreamChatCompletion(context, log, model, includeUsage);
            return;
        }

        var response = new JsonObject
        {
            ["id"] = "chatcmpl-mock-1",
            ["object"] = "chat.completion",
            ["created"] = 1765584000,
            ["model"] = model,
            ["choices"] = new JsonArray(new JsonObject
            {
                ["index"] = 0,
                ["message"] = new JsonObject { ["role"] = "assistant", ["content"] = ReplyText },
                ["finish_reason"] = "stop",
            }),
            ["usage"] = Usage(),
        };

        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(response.ToJsonString(), context.RequestAborted);
    }

    /// <summary>Server-sent events in the shape Azure OpenAI sends them, one flush per event.</summary>
    private static async Task StreamChatCompletion(HttpContext context, RequestLog log, string model, bool includeUsage)
    {
        var ct = context.RequestAborted;
        using var cancelled = ct.Register(log.MarkCancelled);

        var delay = model switch
        {
            "slow-stream" => TimeSpan.FromMilliseconds(300),
            "endless-stream" => TimeSpan.FromMilliseconds(100),
            _ => TimeSpan.Zero,
        };

        context.Response.ContentType = "text/event-stream";
        context.Response.Headers.CacheControl = "no-cache";

        try
        {
            await WriteEvent(context, Chunk(model, new JsonObject { ["role"] = "assistant", ["content"] = "" }, finishReason: null));

            var pieces = ReplyText.Split(' ').Select((word, i) => i == 0 ? word : " " + word).ToList();
            if (model == "endless-stream")
            {
                pieces = [.. Enumerable.Repeat(" more", 600)];
            }

            foreach (var piece in pieces)
            {
                if (delay > TimeSpan.Zero)
                {
                    await Task.Delay(delay, ct);
                }
                await WriteEvent(context, Chunk(model, new JsonObject { ["content"] = piece }, finishReason: null));
            }

            await WriteEvent(context, Chunk(model, new JsonObject(), finishReason: "stop"));

            if (includeUsage)
            {
                var usageChunk = Chunk(model, delta: null, finishReason: null);
                usageChunk["choices"] = new JsonArray();
                usageChunk["usage"] = Usage();
                await WriteEvent(context, usageChunk);
            }

            await context.Response.WriteAsync("data: [DONE]\n\n", ct);
            await context.Response.Body.FlushAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The caller went away; stop streaming. RequestLog has already counted it.
        }
    }

    private static JsonObject Chunk(string model, JsonObject? delta, string? finishReason)
    {
        var chunk = new JsonObject
        {
            ["id"] = "chatcmpl-mock-1",
            ["object"] = "chat.completion.chunk",
            ["created"] = 1765584000,
            ["model"] = model,
        };
        if (delta is not null)
        {
            chunk["choices"] = new JsonArray(new JsonObject
            {
                ["index"] = 0,
                ["delta"] = delta,
                ["finish_reason"] = finishReason,
            });
        }
        return chunk;
    }

    private static async Task WriteEvent(HttpContext context, JsonObject data)
    {
        await context.Response.WriteAsync($"data: {data.ToJsonString()}\n\n", context.RequestAborted);
        await context.Response.Body.FlushAsync(context.RequestAborted);
    }

    private static async Task Responses(HttpContext context)
    {
        var request = await JsonNode.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
        var model = request?["model"]?.GetValue<string>() ?? "unknown";
        if (await TriggeredError(context, model))
        {
            return;
        }

        if (request?["stream"]?.GetValue<bool>() == true)
        {
            await StreamResponse(context, model);
            return;
        }

        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(ResponseObject("resp_mock_1", model).ToJsonString(), context.RequestAborted);
    }

    /// <summary>Responses API streaming: typed events, with usage only on the final response.completed event.</summary>
    private static async Task StreamResponse(HttpContext context, string model)
    {
        context.Response.ContentType = "text/event-stream";
        context.Response.Headers.CacheControl = "no-cache";
        var sequence = 0;

        var created = ResponseObject("resp_mock_1", model);
        created["status"] = "in_progress";
        created["output"] = new JsonArray();
        created["usage"] = null;
        await WriteTypedEvent(context, "response.created", new JsonObject { ["response"] = created }, sequence++);

        foreach (var piece in ReplyText.Split(' ').Select((word, i) => i == 0 ? word : " " + word))
        {
            await WriteTypedEvent(context, "response.output_text.delta", new JsonObject
            {
                ["item_id"] = "msg_mock_1",
                ["output_index"] = 0,
                ["content_index"] = 0,
                ["delta"] = piece,
            }, sequence++);
        }

        await WriteTypedEvent(context, "response.completed", new JsonObject { ["response"] = ResponseObject("resp_mock_1", model) }, sequence);
    }

    private static async Task WriteTypedEvent(HttpContext context, string type, JsonObject data, int sequence)
    {
        data["type"] = type;
        data["sequence_number"] = sequence;
        await context.Response.WriteAsync($"event: {type}\ndata: {data.ToJsonString()}\n\n", context.RequestAborted);
        await context.Response.Body.FlushAsync(context.RequestAborted);
    }

    /// <summary>A completed Responses API object with one output message.</summary>
    private static JsonObject ResponseObject(string id, string model) => new()
    {
        ["id"] = id,
        ["object"] = "response",
        ["created_at"] = 1765584000,
        ["status"] = "completed",
        ["model"] = model,
        ["output"] = new JsonArray(new JsonObject
        {
            ["type"] = "message",
            ["id"] = "msg_mock_1",
            ["status"] = "completed",
            ["role"] = "assistant",
            ["content"] = new JsonArray(new JsonObject
            {
                ["type"] = "output_text",
                ["text"] = ReplyText,
                ["annotations"] = new JsonArray(),
            }),
        }),
        ["usage"] = new JsonObject
        {
            ["input_tokens"] = PromptTokens,
            ["output_tokens"] = CompletionTokens,
            ["total_tokens"] = PromptTokens + CompletionTokens,
        },
    };

    public const int EmbeddingDimensions = 8;

    private static async Task Embeddings(HttpContext context)
    {
        var request = await JsonNode.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
        var model = request?["model"]?.GetValue<string>() ?? "unknown";
        if (await TriggeredError(context, model))
        {
            return;
        }

        var inputs = request?["input"] switch
        {
            JsonArray array => array.Count,
            _ => 1,
        };
        // The OpenAI SDKs ask for base64 by default and decode it themselves.
        var base64 = request?["encoding_format"]?.GetValue<string>() == "base64";
        var vector = Enumerable.Range(1, EmbeddingDimensions).Select(i => i / 10f).ToArray();

        var data = new JsonArray();
        for (var i = 0; i < inputs; i++)
        {
            JsonNode embedding = base64
                ? JsonValue.Create(Convert.ToBase64String(System.Runtime.InteropServices.MemoryMarshal.AsBytes(vector.AsSpan())))
                : new JsonArray([.. vector.Select(v => (JsonNode)JsonValue.Create(v))]);
            data.Add(new JsonObject { ["object"] = "embedding", ["index"] = i, ["embedding"] = embedding });
        }

        var response = new JsonObject
        {
            ["object"] = "list",
            ["model"] = model,
            ["data"] = data,
            ["usage"] = new JsonObject { ["prompt_tokens"] = PromptTokens, ["total_tokens"] = PromptTokens },
        };
        context.Response.ContentType = "application/json";
        await context.Response.WriteAsync(response.ToJsonString(), context.RequestAborted);
    }

    private static JsonObject Usage() => new()
    {
        ["prompt_tokens"] = PromptTokens,
        ["completion_tokens"] = CompletionTokens,
        ["total_tokens"] = PromptTokens + CompletionTokens,
    };

    private static async Task<bool> TriggeredError(HttpContext context, string model)
    {
        switch (model)
        {
            case "trigger-429":
                context.Response.Headers.RetryAfter = "1";
                await WriteError(context, StatusCodes.Status429TooManyRequests, "429", "Rate limit reached for the mock deployment.");
                return true;
            case "trigger-500":
                await WriteError(context, StatusCodes.Status500InternalServerError, "server_error", "The mock had an internal error.");
                return true;
            default:
                return false;
        }
    }

    private static async Task WriteError(HttpContext context, int status, string code, string message)
    {
        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json";
        var error = new JsonObject { ["error"] = new JsonObject { ["code"] = code, ["message"] = message } };
        await context.Response.WriteAsync(error.ToJsonString(), context.RequestAborted);
    }
}
