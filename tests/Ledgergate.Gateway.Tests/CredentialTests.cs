using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Ledgergate.Core.Audit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Ledgergate.Gateway.Tests;

public sealed class CredentialTests(GatewayFixture gateway) : IClassFixture<GatewayFixture>
{
    private const string CallerBearer = "caller-bearer-token-91c2";
    private const string CallerAzureKey = "caller-own-azure-key-5d7e";
    private const string CallerApimKey = "caller-apim-key-0b44";

    private static readonly (string Path, string Body)[] Calls =
    [
        ("/v1/chat/completions", """{"model":"gpt-4o-mini","messages":[{"role":"user","content":"hi"}]}"""),
        ("/v1/chat/completions", """{"model":"gpt-4o-mini","stream":true,"messages":[{"role":"user","content":"hi"}]}"""),
        ("/v1/chat/completions", """{"model":"trigger-429","messages":[{"role":"user","content":"hi"}]}"""),
        ("/v1/chat/completions", """{"model":"trigger-500","messages":[{"role":"user","content":"hi"}]}"""),
        ("/v1/responses", """{"model":"gpt-4o-mini","input":"hi"}"""),
        ("/v1/embeddings", """{"model":"text-embedding-3-small","input":"hi"}"""),
        ("/v1/not-a-route", """{"model":"gpt-4o-mini"}"""),
    ];

    private static HttpRequestMessage CallWithCallerCredentials(string path, string body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {CallerBearer}");
        request.Headers.TryAddWithoutValidation("api-key", CallerAzureKey);
        request.Headers.TryAddWithoutValidation("Ocp-Apim-Subscription-Key", CallerApimKey);
        return request;
    }

    [Fact]
    public async Task Callers_credentials_are_stripped_and_only_the_upstream_key_reaches_Azure()
    {
        await gateway.ResetAsync();
        using var client = gateway.CreateClient();

        foreach (var (path, body) in Calls)
        {
            using var request = CallWithCallerCredentials(path, body);
            using var response = await client.SendAsync(request);
            await response.Content.ReadAsStringAsync();
        }

        var forwarded = gateway.UpstreamRequests.All;
        Assert.Equal(Calls.Length - 1, forwarded.Count); // the unknown path is never forwarded
        foreach (var upstream in forwarded)
        {
            Assert.Equal(GatewayFixture.UpstreamKey, upstream.Headers["api-key"]);
            Assert.False(upstream.Headers.ContainsKey("Authorization"));
            Assert.False(upstream.Headers.ContainsKey("Ocp-Apim-Subscription-Key"));
            var allHeaderValues = string.Join('\n', upstream.Headers.Values);
            Assert.DoesNotContain(CallerBearer, allHeaderValues, StringComparison.Ordinal);
            Assert.DoesNotContain(CallerAzureKey, allHeaderValues, StringComparison.Ordinal);
            Assert.DoesNotContain(CallerApimKey, allHeaderValues, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_upstream_key_never_appears_in_responses_logs_or_audit_events()
    {
        await gateway.ResetAsync();
        using var client = gateway.CreateClient();
        var responses = new StringBuilder();

        foreach (var (path, body) in Calls)
        {
            using var request = CallWithCallerCredentials(path, body);
            using var response = await client.SendAsync(request);
            responses.AppendLine(response.ToString());
            responses.AppendLine(await response.Content.ReadAsStringAsync());
        }
        await Task.Delay(200); // let the last audit events land

        var leaks = new Dictionary<string, string>
        {
            ["responses to the caller"] = responses.ToString(),
            ["gateway logs (all levels)"] = gateway.Logs.Text,
            ["audit events"] = SerializeAsStdoutWould(gateway.Audit.Events),
        };

        Assert.Equal(Calls.Length, gateway.Audit.Events.Count);
        Assert.Contains("chat-completions", gateway.Logs.Text, StringComparison.Ordinal); // proof the logs were captured
        foreach (var (where, text) in leaks)
        {
            Assert.False(text.Contains(GatewayFixture.UpstreamKey, StringComparison.Ordinal), $"the upstream key appeared in {where}");
        }
    }

    [Fact]
    public async Task The_upstream_key_is_not_logged_when_Azure_cannot_be_reached()
    {
        var logs = new CapturedLogs();
        await using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseSetting("Ledgergate:Upstream:Endpoint", "http://127.0.0.1:9/"); // nothing listens here
            web.UseSetting("Ledgergate:Upstream:ApiKey", GatewayFixture.UpstreamKey);
            web.ConfigureTestServices(services => services.AddSingleton<IAuditSink>(new RecordingAuditSink()));
            web.ConfigureLogging(logging => logging.AddProvider(logs).AddFilter<CapturedLogs>(category: null, LogLevel.Trace));
        });
        using var client = factory.CreateClient();

        using var request = CallWithCallerCredentials(Calls[0].Path, Calls[0].Body);
        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        Assert.Contains("127.0.0.1:9", logs.Text, StringComparison.Ordinal); // the failure was logged
        Assert.DoesNotContain(GatewayFixture.UpstreamKey, logs.Text + body, StringComparison.Ordinal);
    }

    [Fact]
    public void Printing_the_options_hides_the_key()
    {
        var options = new UpstreamOptions { Endpoint = new Uri("https://example.openai.azure.com/"), ApiKey = GatewayFixture.UpstreamKey };

        Assert.DoesNotContain(GatewayFixture.UpstreamKey, options.ToString(), StringComparison.Ordinal);
    }

    private static string SerializeAsStdoutWould(IEnumerable<AuditEvent> events)
    {
        using var output = new StringWriter();
        var sink = new StdoutAuditSink(output);
        foreach (var e in events)
        {
            sink.WriteAsync(e).AsTask().GetAwaiter().GetResult();
        }
        return output.ToString();
    }
}
