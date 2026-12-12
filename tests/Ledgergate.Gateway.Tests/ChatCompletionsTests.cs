using System.ClientModel;
using System.Net;
using System.Text;
using Ledgergate.Tools.MockAzureOpenAI;
using OpenAI;
using OpenAI.Chat;

namespace Ledgergate.Gateway.Tests;

public sealed class ChatCompletionsTests(GatewayFixture gateway) : IClassFixture<GatewayFixture>
{
    private ChatClient SdkClient(string model = "gpt-4o-mini") => new(
        model,
        new ApiKeyCredential("caller-placeholder-key"),
        new OpenAIClientOptions { Endpoint = gateway.OpenAIBaseUrl });

    [Fact]
    public async Task OpenAI_dotnet_sdk_completes_a_chat_call_with_only_the_base_url_changed()
    {
        await gateway.ResetAsync();

        ChatCompletion completion = await SdkClient().CompleteChatAsync("Say hello");

        Assert.Equal(MockAzureOpenAIServer.ReplyText, completion.Content[0].Text);
        var forwarded = gateway.UpstreamRequests.Last;
        Assert.Equal("/openai/v1/chat/completions", forwarded.Path);
        Assert.Equal(GatewayFixture.UpstreamKey, forwarded.Headers["api-key"]);
        Assert.False(forwarded.Headers.ContainsKey("Authorization"), "the caller's Authorization header must not reach Azure");
    }

    [Fact]
    public async Task Each_call_writes_one_audit_event_with_route_model_and_status()
    {
        await gateway.ResetAsync();

        await SdkClient("gpt-4o").CompleteChatAsync("Say hello");

        var audit = await gateway.Audit.WaitForSingleAsync();
        Assert.Equal("model", audit.Path);
        Assert.Equal("/v1/chat/completions", audit.Route);
        Assert.Equal("gpt-4o", audit.Model);
        Assert.Equal(200, audit.StatusCode);
        Assert.Equal("unchecked", audit.Decision);
    }

    [Theory]
    [InlineData("trigger-429", HttpStatusCode.TooManyRequests)]
    [InlineData("trigger-500", HttpStatusCode.InternalServerError)]
    public async Task Upstream_errors_pass_through_unchanged(string model, HttpStatusCode expected)
    {
        await gateway.ResetAsync();
        using var client = gateway.CreateClient();
        using var content = new StringContent($$"""{"model":"{{model}}","messages":[{"role":"user","content":"hi"}]}""", Encoding.UTF8, "application/json");

        using var response = await client.PostAsync("/v1/chat/completions", content);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(expected, response.StatusCode);
        Assert.Contains("\"error\"", body, StringComparison.Ordinal);
        if (expected == HttpStatusCode.TooManyRequests)
        {
            Assert.Equal("1", response.Headers.RetryAfter?.ToString());
        }

        var audit = await gateway.Audit.WaitForSingleAsync();
        Assert.Equal((int)expected, audit.StatusCode);
    }

    [Fact]
    public async Task Upstream_errors_reach_the_sdk_as_its_usual_exception()
    {
        await gateway.ResetAsync();

        var error = await Assert.ThrowsAsync<ClientResultException>(() => SdkClient("trigger-429").CompleteChatAsync("hi"));

        Assert.Equal(429, error.Status);
    }

    [Fact]
    public async Task Health_check_is_not_audited()
    {
        await gateway.ResetAsync();
        using var client = gateway.CreateClient();

        using var response = await client.GetAsync("/healthz");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        await Task.Delay(100);
        Assert.Empty(gateway.Audit.Events);
    }
}
