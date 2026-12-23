using System.Net;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Models;
using Xunit;

namespace WionAgent.Runtime.UnitTests.Providers;

public sealed class AdditionalChatProviderTests
{
    [Theory]
    [InlineData("claude-test", true)]
    [InlineData("unexpected-model", false)]
    public async Task AnthropicUsageAndExactModelAreRequired(string returnedModel, bool complete)
    {
        var response = $$$"""
            {"model":"{{{returnedModel}}}","role":"assistant","stop_reason":"end_turn","content":[{"type":"text","text":"{\"ok\":true}"}],
             "usage":{"input_tokens":12,"output_tokens":5}}
            """;
        var handler = new FakeHandler(response);
        using var http = new HttpClient(handler);
        var store = new FakeArtifacts();
        var adapter = new AdditionalChatProvider(http, store, NullLogger<AdditionalChatProvider>.Instance);
        var scope = new ExecutionScope(new(Guid.NewGuid(), Guid.NewGuid()), Guid.NewGuid(), Guid.NewGuid(), "agent", 1, new(null, null));
        var route = new PinnedModelRoute(Guid.NewGuid(), Guid.NewGuid(), "digest", "anthropic", "claude-test", 512);
        var model = new ModelRequest(scope, Guid.NewGuid(), route.ModelVersionId, scope.RunId, new(Guid.NewGuid(), "", "application/json", 1), 512);
        var result = await adapter.SendAsync(model, route, "synthetic-key", default);
        Assert.True(result.IsSuccess);
        Assert.Equal(complete, result.Value.Usage.IsComplete);
        Assert.Equal(complete ? 1 : 0, store.Saves);
        Assert.Equal(1, handler.Calls);
    }

    private sealed class FakeHandler(string response) : HttpMessageHandler
    {
        public int Calls { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            Assert.Equal("https://api.anthropic.com/v1/messages", request.RequestUri!.AbsoluteUri);
            Assert.Equal("synthetic-key", request.Headers.GetValues("x-api-key").Single());
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent(response, Encoding.UTF8, "application/json") });
        }
    }

    private sealed class FakeArtifacts : IRunJsonArtifacts
    {
        public int Saves { get; private set; }
        public Task<Result<string>> ReadAsync(ExecutionScope scope, ArtifactReference reference, CancellationToken ct) =>
            Task.FromResult(Result<string>.Success("""{"System":"Return JSON","User":"input"}"""));
        public Task<Result<ArtifactReference>> SaveAsync(ExecutionScope scope, Guid artifactId, string json, CancellationToken ct)
        {
            Saves++;
            return Task.FromResult(Result<ArtifactReference>.Success(JsonPayload.Reference(artifactId, json)));
        }
    }
}
