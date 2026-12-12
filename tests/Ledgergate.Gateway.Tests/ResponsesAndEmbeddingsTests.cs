using System.ClientModel;
using System.Net;
using Ledgergate.Tools.MockAzureOpenAI;
using OpenAI;
using OpenAI.Responses;

namespace Ledgergate.Gateway.Tests;

public sealed class ResponsesAndEmbeddingsTests(GatewayFixture gateway) : IClassFixture<GatewayFixture>
{
    private OpenAIClient Sdk() => new(
        new ApiKeyCredential("caller-placeholder-key"),
        new OpenAIClientOptions { Endpoint = gateway.OpenAIBaseUrl });

    [Fact]
    public async Task OpenAI_dotnet_sdk_creates_a_response()
    {
        await gateway.ResetAsync();
#pragma warning disable OPENAI001 // the Responses API is marked experimental in the .NET SDK
        var client = Sdk().GetResponsesClient();
        var response = await client.CreateResponseAsync(
            new CreateResponseOptions("gpt-4o-mini", [ResponseItem.CreateUserMessageItem("Say hello")]));
#pragma warning restore OPENAI001

        Assert.Equal(MockAzureOpenAIServer.ReplyText, response.Value.GetOutputText());
        Assert.Equal("/openai/v1/responses", gateway.UpstreamRequests.Last.Path);
        var audit = await gateway.Audit.WaitForSingleAsync();
        Assert.Equal("/v1/responses", audit.Route);
        Assert.Equal("gpt-4o-mini", audit.Model);
    }

    [Fact]
    public async Task OpenAI_dotnet_sdk_retrieves_a_stored_response()
    {
        await gateway.ResetAsync();
#pragma warning disable OPENAI001
        var client = Sdk().GetResponsesClient();
        var response = await client.GetResponseAsync("resp_abc123");
#pragma warning restore OPENAI001

        Assert.Equal("resp_abc123", response.Value.Id);
        Assert.Equal("/openai/v1/responses/resp_abc123", gateway.UpstreamRequests.Last.Path);
    }

    [Fact]
    public async Task OpenAI_dotnet_sdk_generates_embeddings()
    {
        await gateway.ResetAsync();
        var client = Sdk().GetEmbeddingClient("text-embedding-3-small");

        var embedding = await client.GenerateEmbeddingAsync("hello");

        Assert.Equal(MockAzureOpenAIServer.EmbeddingDimensions, embedding.Value.ToFloats().Length);
        Assert.Equal("/openai/v1/embeddings", gateway.UpstreamRequests.Last.Path);
        var audit = await gateway.Audit.WaitForSingleAsync();
        Assert.Equal("/v1/embeddings", audit.Route);
        Assert.Equal("text-embedding-3-small", audit.Model);
    }

    [Theory]
    [InlineData("GET", "/v1/models")]
    [InlineData("GET", "/v1/chat/completions")]
    [InlineData("POST", "/v1/files")]
    [InlineData("POST", "/openai/deployments/gpt-4o/chat/completions")]
    [InlineData("GET", "/")]
    public async Task Unknown_paths_return_404_are_not_forwarded_and_are_still_audited(string method, string path)
    {
        await gateway.ResetAsync();
        using var client = gateway.CreateClient();

        using var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Contains("route_not_found", body, StringComparison.Ordinal);
        Assert.Empty(gateway.UpstreamRequests.All);
        var audit = await gateway.Audit.WaitForSingleAsync();
        Assert.Equal(path, audit.Route);
        Assert.Equal(404, audit.StatusCode);
    }
}
