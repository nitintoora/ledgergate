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

    public void Add(ReceivedRequest request) => _requests.Enqueue(request);

    public void Clear() => _requests.Clear();
}

/// <summary>
/// A small stand-in for the Azure OpenAI v1 API (https://RESOURCE.openai.azure.com/openai/v1/...).
/// It answers with fixed content and fixed token counts, so tests and the demo can run without Azure.
/// Special model names trigger upstream errors: "trigger-429" and "trigger-500".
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

        app.MapPost("/openai/v1/chat/completions", ChatCompletions);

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

    private static async Task ChatCompletions(HttpContext context)
    {
        var request = await JsonNode.ParseAsync(context.Request.Body, cancellationToken: context.RequestAborted);
        var model = request?["model"]?.GetValue<string>() ?? "unknown";

        if (await TriggeredError(context, model))
        {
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
