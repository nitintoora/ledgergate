using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace Ledgergate.Gateway;

/// <summary>
/// The Azure OpenAI resource that Ledgergate forwards model calls to, and where its key comes from.
/// Set these with environment variables, for example
/// <c>Ledgergate__Upstream__Endpoint=https://my-resource.openai.azure.com/</c> and either
/// <c>Ledgergate__Upstream__ApiKey=...</c> or
/// <c>Ledgergate__Upstream__ApiKeySecretUri=https://my-vault.vault.azure.net/secrets/aoai-key</c>.
/// </summary>
public sealed class UpstreamOptions
{
    public const string SectionName = "Ledgergate:Upstream";

    /// <summary>The resource endpoint, such as https://my-resource.openai.azure.com/. Calls go to its /openai/v1/ API.</summary>
    [Required(ErrorMessage = "Set Ledgergate:Upstream:Endpoint to your Azure OpenAI endpoint, for example https://my-resource.openai.azure.com/")]
    public Uri? Endpoint { get; set; }

    /// <summary>The Azure OpenAI key, from an environment variable. Use this or <see cref="ApiKeySecretUri"/>, not both.</summary>
    public string? ApiKey { get; set; }

    /// <summary>
    /// A Key Vault secret holding the Azure OpenAI key, such as https://my-vault.vault.azure.net/secrets/aoai-key.
    /// Read with the gateway's managed identity (DefaultAzureCredential) and refreshed every
    /// <see cref="ApiKeyRefreshMinutes"/> minutes, so a rotated key is picked up without a restart.
    /// </summary>
    public Uri? ApiKeySecretUri { get; set; }

    [Range(1, 1440)]
    public int ApiKeyRefreshMinutes { get; set; } = 10;

    /// <summary>Never print the key, even by accident.</summary>
    public override string ToString() =>
        $"Endpoint={Endpoint}, ApiKey={(ApiKey is null ? "(not set)" : "(set, hidden)")}, ApiKeySecretUri={ApiKeySecretUri}";
}

/// <summary>Exactly one key source, and a Key Vault reference that looks like one.</summary>
public sealed class UpstreamOptionsValidator : IValidateOptions<UpstreamOptions>
{
    public ValidateOptionsResult Validate(string? name, UpstreamOptions options)
    {
        var hasKey = !string.IsNullOrWhiteSpace(options.ApiKey);
        var hasSecret = options.ApiKeySecretUri is not null;

        if (hasKey == hasSecret)
        {
            return ValidateOptionsResult.Fail(
                "Set exactly one of Ledgergate:Upstream:ApiKey (for example with the Ledgergate__Upstream__ApiKey environment variable) " +
                "or Ledgergate:Upstream:ApiKeySecretUri (a Key Vault secret URI)");
        }

        if (hasSecret && (options.ApiKeySecretUri!.Scheme != Uri.UriSchemeHttps
            || !options.ApiKeySecretUri.AbsolutePath.StartsWith("/secrets/", StringComparison.OrdinalIgnoreCase)))
        {
            return ValidateOptionsResult.Fail(
                "Ledgergate:Upstream:ApiKeySecretUri must be a Key Vault secret URI such as https://my-vault.vault.azure.net/secrets/aoai-key");
        }

        return ValidateOptionsResult.Success;
    }
}
