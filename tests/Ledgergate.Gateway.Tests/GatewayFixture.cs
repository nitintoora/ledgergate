using System.Collections.Concurrent;
using Ledgergate.Core.Audit;
using Ledgergate.Tools.MockAzureOpenAI;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace Ledgergate.Gateway.Tests;

/// <summary>Collects audit events in memory instead of printing them.</summary>
public sealed class RecordingAuditSink : IAuditSink
{
    private readonly ConcurrentQueue<AuditEvent> _events = new();

    public IReadOnlyList<AuditEvent> Events => [.. _events];

    public ValueTask WriteAsync(AuditEvent auditEvent, CancellationToken cancellationToken = default)
    {
        _events.Enqueue(auditEvent);
        return ValueTask.CompletedTask;
    }

    public void Clear() => _events.Clear();

    /// <summary>Audit events are written after the response finishes, so give the server a moment.</summary>
    public async Task<AuditEvent> WaitForSingleAsync(TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (DateTime.UtcNow < deadline)
        {
            if (!_events.IsEmpty)
            {
                await Task.Delay(50);
                return Assert.Single(Events);
            }
            await Task.Delay(20);
        }
        throw new TimeoutException("no audit event was written");
    }
}

/// <summary>
/// Ledgergate on a real Kestrel port, pointed at the mock Azure OpenAI, with an in-memory audit sink.
/// Shared by the tests in a class; call <see cref="ResetAsync"/> at the start of each test.
/// </summary>
public sealed class GatewayFixture : IAsyncLifetime
{
    public const string UpstreamKey = "upstream-secret-key-7f3a";

    private WebApplication? _upstream;
    private WebApplicationFactory<Program>? _factory;

    public RecordingAuditSink Audit { get; } = new();

    public RequestLog UpstreamRequests => _upstream!.Services.GetRequiredService<RequestLog>();

    public Uri BaseAddress { get; private set; } = null!;

    /// <summary>The base URL an OpenAI SDK client uses: the only thing that changes when moving to Ledgergate.</summary>
    public Uri OpenAIBaseUrl => new(BaseAddress, "/v1");

    public HttpClient CreateClient() => new() { BaseAddress = BaseAddress };

    public async Task InitializeAsync()
    {
        var (app, upstreamAddress) = await MockAzureOpenAIServer.StartAsync(UpstreamKey);
        _upstream = app;

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseUrls("http://127.0.0.1:0");
            web.UseSetting("Ledgergate:Upstream:Endpoint", upstreamAddress.ToString());
            web.UseSetting("Ledgergate:Upstream:ApiKey", UpstreamKey);
            web.ConfigureTestServices(services => services.AddSingleton<IAuditSink>(Audit));
        });
        _factory.UseKestrel();
        _factory.StartServer();
        var addresses = _factory.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses;
        BaseAddress = new Uri(addresses.First());
    }

    public Task ResetAsync()
    {
        Audit.Clear();
        UpstreamRequests.Clear();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (_factory is not null)
        {
            await _factory.DisposeAsync();
        }
        if (_upstream is not null)
        {
            await _upstream.DisposeAsync();
        }
    }
}
