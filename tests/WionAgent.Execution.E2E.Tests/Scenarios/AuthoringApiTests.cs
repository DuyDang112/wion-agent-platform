using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class AuthoringApiTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task AuthenticatedHttpPreviewAndPublishUseSameCompilerAndPinnedDeployment()
    {
        await using var api = await fixture.StartAuthoringAsync();
        var workflow = fixture.Definitions.Read("refund-parallel");
        var agents = fixture.Definitions.Capabilities().Where(a => a.Name == "orders.refund-reviewer").ToArray();
        var request = new { workflow, agents, provider = "mock" };
        using (var denied = await api.Client.PostAsJsonAsync("v1/workflows/validate", request))
            Assert.Equal(HttpStatusCode.Unauthorized, denied.StatusCode);

        api.Authenticate();
        using (var response = await api.Client.PostAsJsonAsync("v1/workflows/validate", request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var preview = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("dag-v2", preview.GetProperty("compilerVersion").GetString());
            Assert.Equal(7, preview.GetProperty("nodes").GetInt32());
        }
        api.Authenticate("publisher");
        using (var response = await api.Client.PostAsJsonAsync("v1/workflows/publish", request))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var published = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(fixture.Parallel, published.GetProperty("deploymentId").GetGuid());
        }
        api.Authenticate("editor");
        using (var response = await api.Client.PostAsJsonAsync("v1/workflows/validate",
            new { workflow = workflow with { Entrypoint = "missing" }, agents, provider = "mock" }))
            Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);

        using var malformed = new StringContent("""{"workflow":null,"workflow":null}""", Encoding.UTF8, "application/json");
        using var malformedResponse = await api.Client.PostAsync("v1/workflows/validate", malformed);
        Assert.Equal(HttpStatusCode.BadRequest, malformedResponse.StatusCode);
    }
}
