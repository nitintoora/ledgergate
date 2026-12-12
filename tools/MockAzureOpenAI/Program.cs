namespace Ledgergate.Tools.MockAzureOpenAI;

/// <summary>
/// A stand-in for the Azure OpenAI v1 API, for tests and the local demo. Not a real model.
/// <code>dotnet run --project tools/MockAzureOpenAI -- --urls http://localhost:5100</code>
/// The mock accepts calls only with the api-key header set to MOCK_API_KEY (default "mock-key").
/// </summary>
internal static class MockProgram
{
    public static async Task Main(string[] args)
    {
        var apiKey = Environment.GetEnvironmentVariable("MOCK_API_KEY") is { Length: > 0 } key ? key : "mock-key";
        var app = MockAzureOpenAIServer.Build(args, apiKey);
        await app.RunAsync();
    }
}
