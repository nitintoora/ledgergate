using System.ClientModel;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Text;
using Ledgergate.Tools.MockAzureOpenAI;
using OpenAI;
using OpenAI.Chat;

namespace Ledgergate.Gateway.Tests;

public sealed class StreamingTests(GatewayFixture gateway) : IClassFixture<GatewayFixture>
{
    private ChatClient SdkClient(string model) => new(
        model,
        new ApiKeyCredential("caller-placeholder-key"),
        new OpenAIClientOptions { Endpoint = gateway.OpenAIBaseUrl });

    [Fact]
    public async Task OpenAI_dotnet_sdk_streams_a_chat_call()
    {
        await gateway.ResetAsync();
        var text = new StringBuilder();

        await foreach (var update in SdkClient("gpt-4o-mini").CompleteChatStreamingAsync("Say hello"))
        {
            foreach (var part in update.ContentUpdate)
            {
                text.Append(part.Text);
            }
        }

        Assert.Equal(MockAzureOpenAIServer.ReplyText, text.ToString());
        var audit = await gateway.Audit.WaitForSingleAsync();
        Assert.Equal(200, audit.StatusCode);
    }

    [Fact]
    public async Task Chunks_reach_the_client_as_they_arrive_from_upstream()
    {
        await gateway.ResetAsync();
        // The mock sends 6 content chunks 300 ms apart, so the whole stream takes about 1.8 s.
        var clock = Stopwatch.StartNew();
        var arrivals = new List<TimeSpan>();

        await foreach (var update in SdkClient("slow-stream").CompleteChatStreamingAsync("Say hello"))
        {
            if (update.ContentUpdate.Count > 0 && update.ContentUpdate[0].Text.Length > 0)
            {
                arrivals.Add(clock.Elapsed);
            }
        }

        Assert.Equal(6, arrivals.Count);
        var spread = arrivals[^1] - arrivals[0];
        // If Ledgergate buffered the response, every chunk would arrive at once at the end.
        Assert.True(spread > TimeSpan.FromMilliseconds(1000), $"chunks arrived within {spread.TotalMilliseconds} ms of each other");
    }

    [Fact]
    public async Task A_client_disconnect_cancels_the_upstream_call_and_is_still_audited()
    {
        await gateway.ResetAsync();
        using var client = gateway.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/v1/chat/completions")
        {
            Content = new StringContent("""{"model":"endless-stream","stream":true,"messages":[{"role":"user","content":"hi"}]}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));

        using (var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead))
        {
            Assert.Equal("text/event-stream", response.Content.Headers.ContentType?.MediaType);
            await using var stream = await response.Content.ReadAsStreamAsync();
            using var reader = new StreamReader(stream);
            var first = await reader.ReadLineAsync();
            Assert.StartsWith("data: ", first, StringComparison.Ordinal);
        } // disposing the response closes the connection mid-stream

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (gateway.UpstreamRequests.CancelledStreams == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(50);
        }

        Assert.Equal(1, gateway.UpstreamRequests.CancelledStreams);
        var audit = await gateway.Audit.WaitForSingleAsync();
        Assert.Equal("endless-stream", audit.Model);
    }
}
