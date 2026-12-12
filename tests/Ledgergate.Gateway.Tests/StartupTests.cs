using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Options;

namespace Ledgergate.Gateway.Tests;

public sealed class StartupTests
{
    [Fact]
    public void Gateway_refuses_to_start_without_an_upstream_endpoint_and_key()
    {
        using var factory = new WebApplicationFactory<Program>();

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        var validation = FindInner<OptionsValidationException>(error);
        Assert.NotNull(validation);
        Assert.Contains(validation.Failures, f => f.Contains("Ledgergate:Upstream:Endpoint", StringComparison.Ordinal));
        Assert.Contains(validation.Failures, f => f.Contains("Ledgergate:Upstream:ApiKey", StringComparison.Ordinal));
    }

    private static T? FindInner<T>(Exception? e) where T : Exception
    {
        while (e is not null)
        {
            if (e is T match)
            {
                return match;
            }
            e = e.InnerException;
        }
        return null;
    }
}
