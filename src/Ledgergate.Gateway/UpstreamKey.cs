using Azure.Identity;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Options;

namespace Ledgergate.Gateway;

/// <summary>Supplies the Azure OpenAI key that Ledgergate sends upstream. The key never leaves this type except in that header.</summary>
public interface IUpstreamKeyProvider
{
    ValueTask<string> GetKeyAsync(CancellationToken cancellationToken);
}

/// <summary>Reads a secret value. Behind an interface so tests don't need a real Key Vault.</summary>
public interface ISecretSource
{
    Task<string> GetSecretAsync(Uri secretUri, CancellationToken cancellationToken);
}

/// <summary>Key Vault through the gateway's managed identity (or any other DefaultAzureCredential source).</summary>
public sealed class KeyVaultSecretSource : ISecretSource
{
    private readonly DefaultAzureCredential _credential = new();

    public async Task<string> GetSecretAsync(Uri secretUri, CancellationToken cancellationToken)
    {
        var id = new KeyVaultSecretIdentifier(secretUri);
        var client = new SecretClient(id.VaultUri, _credential);
        var secret = await client.GetSecretAsync(id.Name, id.Version, cancellationToken);
        return secret.Value.Value;
    }
}

/// <summary>
/// Picks the key source from <see cref="UpstreamOptions"/>: the configured key as is, or the Key Vault secret,
/// cached and refreshed. If a refresh fails, the last good key keeps working and the failure is logged without the key.
/// </summary>
public sealed partial class UpstreamKeyProvider(
    IOptions<UpstreamOptions> options,
    ISecretSource secrets,
    TimeProvider time,
    ILogger<UpstreamKeyProvider> logger) : IUpstreamKeyProvider, IDisposable
{
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private string? _cached;
    private DateTimeOffset _expires;

    public async ValueTask<string> GetKeyAsync(CancellationToken cancellationToken)
    {
        var o = options.Value;
        if (o.ApiKeySecretUri is null)
        {
            return o.ApiKey!;
        }

        if (_cached is not null && time.GetUtcNow() < _expires)
        {
            return _cached;
        }

        await _refresh.WaitAsync(cancellationToken);
        try
        {
            if (_cached is not null && time.GetUtcNow() < _expires)
            {
                return _cached;
            }

            try
            {
                _cached = await secrets.GetSecretAsync(o.ApiKeySecretUri, cancellationToken);
                _expires = time.GetUtcNow().AddMinutes(o.ApiKeyRefreshMinutes);
                LogKeyLoaded(logger, o.ApiKeySecretUri);
            }
            catch (Exception ex) when (_cached is not null && ex is not OperationCanceledException)
            {
                // Keep serving with the last good key and try again in a minute.
                _expires = time.GetUtcNow().AddMinutes(1);
                LogRefreshFailed(logger, o.ApiKeySecretUri, ex.GetType().Name);
            }

            return _cached;
        }
        finally
        {
            _refresh.Release();
        }
    }

    public void Dispose() => _refresh.Dispose();

    [LoggerMessage(Level = LogLevel.Information, Message = "Loaded the upstream key from {SecretUri}")]
    private static partial void LogKeyLoaded(ILogger logger, Uri secretUri);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not refresh the upstream key from {SecretUri} ({Error}); still using the previous key")]
    private static partial void LogRefreshFailed(ILogger logger, Uri secretUri, string error);
}

/// <summary>Loads the key once at startup, so a wrong secret URI or missing permission stops the gateway instead of failing every call.</summary>
public sealed class UpstreamKeyWarmup(IUpstreamKeyProvider keys) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken) => await keys.GetKeyAsync(cancellationToken);

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
