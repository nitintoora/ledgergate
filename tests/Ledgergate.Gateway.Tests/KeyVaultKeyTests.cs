using Ledgergate.Tools.MockAzureOpenAI;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OpenAI;
using OpenAI.Chat;

namespace Ledgergate.Gateway.Tests;

/// <summary>Stands in for Key Vault: returns queued values, or throws when told to.</summary>
public sealed class FakeSecretSource : ISecretSource
{
    private readonly Queue<Func<string>> _answers = new();

    public List<Uri> Requests { get; } = [];

    public FakeSecretSource Returns(string value)
    {
        _answers.Enqueue(() => value);
        return this;
    }

    public FakeSecretSource Fails()
    {
        _answers.Enqueue(() => throw new InvalidOperationException("Key Vault said no"));
        return this;
    }

    public Task<string> GetSecretAsync(Uri secretUri, CancellationToken cancellationToken)
    {
        Requests.Add(secretUri);
        var answer = _answers.Count > 1 ? _answers.Dequeue() : _answers.Peek();
        return Task.FromResult(answer());
    }
}

public sealed class ManualClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 12, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan by) => _now += by;
}

public sealed class KeyVaultGatewayFixture : GatewayFixture
{
    public static readonly Uri SecretUri = new("https://test-vault.vault.azure.net/secrets/aoai-key");

    public FakeSecretSource Secrets { get; } = new FakeSecretSource().Returns(UpstreamKey);

    protected override void ConfigureGateway(IWebHostBuilder web)
    {
        web.UseSetting("Ledgergate:Upstream:ApiKeySecretUri", SecretUri.ToString());
        web.ConfigureTestServices(services => services.AddSingleton<ISecretSource>(Secrets));
    }
}

public sealed class KeyVaultKeyTests(KeyVaultGatewayFixture gateway) : IClassFixture<KeyVaultGatewayFixture>
{
    private static readonly Uri SecretUri = KeyVaultGatewayFixture.SecretUri;

    private static UpstreamKeyProvider Provider(FakeSecretSource secrets, ManualClock clock) => new(
        Options.Create(new UpstreamOptions { Endpoint = new Uri("https://x.openai.azure.com/"), ApiKeySecretUri = SecretUri }),
        secrets,
        clock,
        NullLogger<UpstreamKeyProvider>.Instance);

    [Fact]
    public async Task Gateway_uses_the_key_from_Key_Vault_and_does_not_read_it_on_every_call()
    {
        await gateway.ResetAsync();
        var client = new ChatClient("gpt-4o-mini", new System.ClientModel.ApiKeyCredential("unused"), new OpenAIClientOptions { Endpoint = gateway.OpenAIBaseUrl });

        for (var i = 0; i < 3; i++)
        {
            ChatCompletion completion = await client.CompleteChatAsync("hi");
            Assert.Equal(MockAzureOpenAIServer.ReplyText, completion.Content[0].Text);
        }

        Assert.Equal(GatewayFixture.UpstreamKey, gateway.UpstreamRequests.Last.Headers["api-key"]);
        Assert.Equal([SecretUri], gateway.Secrets.Requests); // read once at startup, then cached
    }

    [Fact]
    public async Task A_rotated_key_is_picked_up_after_the_refresh_interval()
    {
        var clock = new ManualClock();
        var secrets = new FakeSecretSource().Returns("key-1").Returns("key-2");
        using var provider = Provider(secrets, clock);

        Assert.Equal("key-1", await provider.GetKeyAsync(default));
        clock.Advance(TimeSpan.FromMinutes(9));
        Assert.Equal("key-1", await provider.GetKeyAsync(default));
        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal("key-2", await provider.GetKeyAsync(default));
    }

    [Fact]
    public async Task A_failed_refresh_keeps_the_last_good_key()
    {
        var clock = new ManualClock();
        var secrets = new FakeSecretSource().Returns("key-1").Fails();
        using var provider = Provider(secrets, clock);

        Assert.Equal("key-1", await provider.GetKeyAsync(default));
        clock.Advance(TimeSpan.FromMinutes(11));
        Assert.Equal("key-1", await provider.GetKeyAsync(default));
    }

    [Fact]
    public async Task A_failed_first_read_is_an_error()
    {
        using var provider = Provider(new FakeSecretSource().Fails(), new ManualClock());

        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetKeyAsync(default).AsTask());
    }

    [Fact]
    public void Gateway_does_not_start_when_the_Key_Vault_read_fails()
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(web =>
        {
            web.UseSetting("Ledgergate:Upstream:Endpoint", "https://x.openai.azure.com/");
            web.UseSetting("Ledgergate:Upstream:ApiKeySecretUri", SecretUri.ToString());
            web.ConfigureTestServices(services => services.AddSingleton<ISecretSource>(new FakeSecretSource().Fails()));
        });

        Assert.ThrowsAny<InvalidOperationException>(() => factory.CreateClient());
    }

    [Theory]
    [InlineData("key", "https://v.vault.azure.net/secrets/k", false)] // both set
    [InlineData(null, null, false)] // neither set
    [InlineData(null, "http://v.vault.azure.net/secrets/k", false)] // not https
    [InlineData(null, "https://v.vault.azure.net/keys/k", false)] // not a secret
    [InlineData("key", null, true)]
    [InlineData(null, "https://v.vault.azure.net/secrets/k", true)]
    [InlineData(null, "https://v.vault.azure.net/secrets/k/0123abcd", true)]
    public void Exactly_one_key_source_must_be_set(string? apiKey, string? secretUri, bool valid)
    {
        var options = new UpstreamOptions
        {
            Endpoint = new Uri("https://x.openai.azure.com/"),
            ApiKey = apiKey,
            ApiKeySecretUri = secretUri is null ? null : new Uri(secretUri),
        };

        var result = new UpstreamOptionsValidator().Validate(name: null, options);

        Assert.Equal(valid, result.Succeeded);
    }
}
