using System.ClientModel;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
using Ledgergate.Core.Audit;
using Ledgergate.Tools.MockAzureOpenAI;
using OpenAI;
using OpenAI.Chat;
using OpenAI.Responses;

namespace Ledgergate.Gateway.Tests;

public sealed class TokenCountTests(GatewayFixture gateway) : IClassFixture<GatewayFixture>
{
    private const int Prompt = MockAzureOpenAIServer.PromptTokens;
    private const int Completion = MockAzureOpenAIServer.CompletionTokens;

    private OpenAIClient Sdk() => new(new ApiKeyCredential("unused"), new OpenAIClientOptions { Endpoint = gateway.OpenAIBaseUrl });

    [Fact]
    public async Task Chat_call_records_prompt_and_completion_tokens()
    {
        await gateway.ResetAsync();

        await Sdk().GetChatClient("gpt-4o-mini").CompleteChatAsync("hi");

        AssertTokens(await gateway.Audit.WaitForSingleAsync(), Prompt, Completion);
    }

    [Fact]
    public async Task Streamed_chat_call_records_tokens_even_when_the_caller_did_not_ask_for_usage()
    {
        await gateway.ResetAsync();
        var text = new StringBuilder();

        await foreach (var update in Sdk().GetChatClient("gpt-4o-mini").CompleteChatStreamingAsync("hi"))
        {
            foreach (var part in update.ContentUpdate)
            {
                text.Append(part.Text);
            }
        }

        Assert.Equal(MockAzureOpenAIServer.ReplyText, text.ToString());
        AssertTokens(await gateway.Audit.WaitForSingleAsync(), Prompt, Completion);
    }

    [Fact]
    public async Task Caller_who_did_not_ask_for_usage_gets_the_stream_unchanged()
    {
        await gateway.ResetAsync();

        var events = await RawStream("""{"model":"gpt-4o-mini","stream":true,"messages":[{"role":"user","content":"hi"}]}""");

        // Ledgergate asked Azure for usage...
        var forwarded = JsonNode.Parse(gateway.UpstreamRequests.Last.Body)!;
        Assert.True(forwarded["stream_options"]!["include_usage"]!.GetValue<bool>());
        // ...but the caller sees no usage-only chunk, which it never asked for.
        Assert.Equal("[DONE]", events[^1]);
        Assert.DoesNotContain(events, e => e.Contains("\"usage\":{", StringComparison.Ordinal));
        Assert.All(events[..^1], e => Assert.NotEmpty(JsonNode.Parse(e)!["choices"]!.AsArray()));
        AssertTokens(await gateway.Audit.WaitForSingleAsync(), Prompt, Completion);
    }

    [Fact]
    public async Task Caller_who_asked_for_usage_still_gets_the_usage_chunk()
    {
        await gateway.ResetAsync();

        var events = await RawStream("""{"model":"gpt-4o-mini","stream":true,"stream_options":{"include_usage":true},"messages":[{"role":"user","content":"hi"}]}""");

        var usageChunk = JsonNode.Parse(events[^2])!;
        Assert.Empty(usageChunk["choices"]!.AsArray());
        Assert.Equal(Prompt, usageChunk["usage"]!["prompt_tokens"]!.GetValue<int>());
        AssertTokens(await gateway.Audit.WaitForSingleAsync(), Prompt, Completion);
    }

    [Fact]
    public async Task Response_call_records_input_and_output_tokens()
    {
        await gateway.ResetAsync();
#pragma warning disable OPENAI001
        await Sdk().GetResponsesClient().CreateResponseAsync(new CreateResponseOptions("gpt-4o-mini", [ResponseItem.CreateUserMessageItem("hi")]));
#pragma warning restore OPENAI001

        AssertTokens(await gateway.Audit.WaitForSingleAsync(), Prompt, Completion);
    }

    [Fact]
    public async Task Streamed_response_call_records_tokens_from_the_completed_event()
    {
        await gateway.ResetAsync();
        var text = new StringBuilder();
#pragma warning disable OPENAI001
        var options = new CreateResponseOptions("gpt-4o-mini", [ResponseItem.CreateUserMessageItem("hi")]) { StreamingEnabled = true };
        await foreach (var update in await Sdk().GetResponsesClient().CreateResponseStreamingAsync(options))
        {
            if (update is StreamingResponseOutputTextDeltaUpdate delta)
            {
                text.Append(delta.Delta);
            }
        }
#pragma warning restore OPENAI001

        Assert.Equal(MockAzureOpenAIServer.ReplyText, text.ToString());
        AssertTokens(await gateway.Audit.WaitForSingleAsync(), Prompt, Completion);
    }

    [Fact]
    public async Task Embeddings_call_records_prompt_tokens()
    {
        await gateway.ResetAsync();

        await Sdk().GetEmbeddingClient("text-embedding-3-small").GenerateEmbeddingAsync("hi");

        AssertTokens(await gateway.Audit.WaitForSingleAsync(), Prompt, completion: null);
    }

    [Fact]
    public async Task Ledgergate_asks_Azure_for_an_uncompressed_response_so_it_can_read_usage()
    {
        await gateway.ResetAsync();
        using var client = gateway.CreateClient();
        client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Encoding", "gzip, deflate, br");
        using var content = new StringContent("""{"model":"gpt-4o-mini","messages":[{"role":"user","content":"hi"}]}""", Encoding.UTF8, "application/json");

        using var response = await client.PostAsync("/v1/chat/completions", content);

        Assert.False(gateway.UpstreamRequests.Last.Headers.ContainsKey("Accept-Encoding"));
        AssertTokens(await gateway.Audit.WaitForSingleAsync(), Prompt, Completion);
    }

    [Fact]
    public async Task Every_event_validates_against_the_published_schema()
    {
        await gateway.ResetAsync();
        var schema = JsonSchema.FromText(await File.ReadAllTextAsync("audit-event.schema.json"));
        using var client = gateway.CreateClient();
        string[] bodies =
        [
            """{"model":"gpt-4o-mini","messages":[{"role":"user","content":"hi"}]}""",
            """{"model":"gpt-4o-mini","stream":true,"messages":[{"role":"user","content":"hi"}]}""",
            """{"model":"trigger-429","messages":[{"role":"user","content":"hi"}]}""",
        ];
        foreach (var body in bodies)
        {
            using var content = new StringContent(body, Encoding.UTF8, "application/json");
            using var r = await client.PostAsync("/v1/chat/completions", content);
            await r.Content.ReadAsStringAsync();
        }
        using (var notFound = await client.GetAsync("/v1/models"))
        {
            await notFound.Content.ReadAsStringAsync();
        }
        await Sdk().GetEmbeddingClient("text-embedding-3-small").GenerateEmbeddingAsync("hi");
        await Task.Delay(200);

        using var output = new StringWriter();
        var sink = new StdoutAuditSink(output);
        foreach (var e in gateway.Audit.Events)
        {
            await sink.WriteAsync(e);
        }
        var lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(5, lines.Length);
        var tampered = lines[0].Replace("\"decision\":\"unchecked\"", "\"decision\":\"maybe\"", StringComparison.Ordinal);
        Assert.False(schema.Evaluate(JsonDocument.Parse(tampered).RootElement).IsValid, "the schema check must reject a bad event");
        foreach (var line in lines)
        {
            var result = schema.Evaluate(JsonDocument.Parse(line).RootElement, new EvaluationOptions { OutputFormat = OutputFormat.List });
            Assert.True(result.IsValid, $"{line}\n{JsonSerializer.Serialize(result)}");
        }
    }

    private async Task<List<string>> RawStream(string body)
    {
        using var client = gateway.CreateClient();
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        using var response = await client.PostAsync("/v1/chat/completions", content);
        var text = await response.Content.ReadAsStringAsync();
        return [.. text.Split("\n\n", StringSplitOptions.RemoveEmptyEntries).Select(e => e["data: ".Length..])];
    }

    private static void AssertTokens(AuditEvent audit, int prompt, int? completion)
    {
        Assert.Equal(prompt, audit.PromptTokens);
        Assert.Equal(completion, audit.CompletionTokens);
    }
}
