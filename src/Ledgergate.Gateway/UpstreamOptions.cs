using System.ComponentModel.DataAnnotations;

namespace Ledgergate.Gateway;

/// <summary>
/// The Azure OpenAI resource that Ledgergate forwards model calls to.
/// Set these with environment variables, for example
/// <c>Ledgergate__Upstream__Endpoint=https://my-resource.openai.azure.com/</c> and <c>Ledgergate__Upstream__ApiKey=...</c>.
/// </summary>
public sealed class UpstreamOptions
{
    public const string SectionName = "Ledgergate:Upstream";

    /// <summary>The resource endpoint, such as https://my-resource.openai.azure.com/. Calls go to its /openai/v1/ API.</summary>
    [Required(ErrorMessage = "Set Ledgergate:Upstream:Endpoint to your Azure OpenAI endpoint, for example https://my-resource.openai.azure.com/")]
    public Uri? Endpoint { get; set; }

    /// <summary>The Azure OpenAI key Ledgergate sends upstream. Callers never see it and never send it.</summary>
    [Required(ErrorMessage = "Set Ledgergate:Upstream:ApiKey (for example with the Ledgergate__Upstream__ApiKey environment variable)")]
    public string? ApiKey { get; set; }

    /// <summary>Never print the key, even by accident.</summary>
    public override string ToString() => $"Endpoint={Endpoint}";
}
