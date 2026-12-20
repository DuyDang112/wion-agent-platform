using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class ControlPlaneConsentTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task OperatorConsentAndRevocationViaApi()
    {
        await using var api = await fixture.StartAuthoringAsync();
        api.Authenticate("operator");
        var id = Guid.NewGuid();
        var deploymentId = fixture.Conversation;
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await api.Client.PostAsJsonAsync("v1/conversations",
            new { conversationId = id, deploymentId, consentAttested = false })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.PostAsJsonAsync("v1/conversations",
            new { conversationId = id, deploymentId, consentAttested = true })).StatusCode);
        for (int i = 0; i < 2; i++)
        {
            var runId = Guid.NewGuid();
            Assert.Equal(HttpStatusCode.Accepted, (await api.Client.PostAsJsonAsync("v1/runs",
                new { runId, deploymentId, budgetUsd = 0.05m, input = new { orderId = "ORD-1001" }, conversationId = id })).StatusCode);
            ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(runId), "completed", 1, 0.00184m);
        }
        var state = await api.Client.GetFromJsonAsync<JsonElement>($"v1/conversations/{id}");
        Assert.Equal(2, state.GetProperty("revision").GetInt64());
        Assert.True(state.GetProperty("consent").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.PostAsync($"v1/conversations/{id}/revoke", null)).StatusCode);
        state = await api.Client.GetFromJsonAsync<JsonElement>($"v1/conversations/{id}");
        Assert.False(state.GetProperty("consent").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client.PostAsJsonAsync("v1/runs",
            new { runId = Guid.NewGuid(), deploymentId, budgetUsd = 0.05m, input = new { orderId = "ORD-1001" }, conversationId = id })).StatusCode);
    }

    [E2EFact]
    public async Task KnowledgeRevocationViaApiPreservesImmutableManifest()
    {
        await using var api = await fixture.StartAuthoringAsync();
        api.Authenticate("editor");
        var bundle = await api.Client.GetFromJsonAsync<JsonElement>("v1/catalog/examples/order-agent-collaboration");
        var workflow = fixture.Definitions.Read("order-agent-collaboration") with { Name = "acl-" + Guid.NewGuid().ToString("N") };
        var request = new { workflow, agents = bundle.GetProperty("agents"), provider = "mock" };
        api.Authenticate("publisher");
        var publish = await api.Client.PostAsJsonAsync("v1/workflows/publish", request);
        Assert.True(publish.IsSuccessStatusCode, await publish.Content.ReadAsStringAsync());
        var id = (await publish.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deploymentId").GetGuid();
        var manifest = await api.Client.GetFromJsonAsync<JsonElement>($"v1/deployments/{id}");
        var documents = await api.Client.GetFromJsonAsync<JsonElement>($"v1/deployments/{id}/knowledge");
        var doc = Assert.Single(documents.EnumerateArray()).GetProperty("documentVersion").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.PostAsync($"v1/deployments/{id}/knowledge/{doc}/revoke", null)).StatusCode);
        var again = await api.Client.PostAsJsonAsync("v1/workflows/publish", request);
        Assert.Equal(id, (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deploymentId").GetGuid());
        documents = await api.Client.GetFromJsonAsync<JsonElement>($"v1/deployments/{id}/knowledge");
        Assert.False(Assert.Single(documents.EnumerateArray()).GetProperty("enabled").GetBoolean());
        var newManifest = await api.Client.GetFromJsonAsync<JsonElement>($"v1/deployments/{id}");
        Assert.Equal(manifest.GetProperty("deployment").GetProperty("digest").GetString(),
            newManifest.GetProperty("deployment").GetProperty("digest").GetString());
        api.Authenticate("operator");
        var runId = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Accepted, (await api.Client.PostAsJsonAsync("v1/runs",
            new { runId, deploymentId = id, budgetUsd = 0.05m, input = new { orderId = "ORD-1001" } })).StatusCode);
        ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(runId), "failed", 0, 0m);
    }
}
