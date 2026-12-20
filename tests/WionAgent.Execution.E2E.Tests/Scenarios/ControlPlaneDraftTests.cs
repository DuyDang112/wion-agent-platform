using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class ControlPlaneDraftTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task SwaggerDescribesProtectedApisAndEmbeddedExamplesCompile()
    {
        await using var api = await fixture.StartAuthoringAsync();
        using var ui = await api.Client.GetAsync("swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, ui.StatusCode);
        var spec = await api.Client.GetFromJsonAsync<JsonElement>("swagger/v1/swagger.json");
        Assert.Contains(spec.GetProperty("paths").EnumerateObject(), p => p.Name.TrimEnd('/') == "/v1/runs");
        Assert.True(spec.GetProperty("components").GetProperty("securitySchemes").TryGetProperty("bearer", out _));
        api.Authenticate();
        var names = (await api.Client.GetFromJsonAsync<string[]>("v1/catalog/examples"))!;
        Assert.Contains("order-agent-collaboration", names);
        foreach (var name in names)
        {
            var definition = await api.Client.GetFromJsonAsync<JsonElement>("v1/catalog/examples/" + name);
            using var result = await api.Client.PostAsJsonAsync("v1/workflows/validate", definition);
            Assert.True(result.IsSuccessStatusCode, $"Example {name}: {result.StatusCode} {await result.Content.ReadAsStringAsync()}");
        }
    }

    [E2EFact]
    public async Task YamlImportUsesStrictParserAndNeverPublishes()
    {
        await using var api = await fixture.StartAuthoringAsync();
        api.Authenticate();
        var request = new { workflowYaml = fixture.Definitions.WorkflowYaml("refund-dynamic"), agentYaml = Array.Empty<string>(), provider = "mock" };
        var imported = await api.Client.PostAsJsonAsync("v1/workflows/import-yaml", request);
        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
        var bundle = await imported.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, (await api.Client.PostAsJsonAsync("v1/workflows/validate", bundle)).StatusCode);
        var invalid = await api.Client.PostAsJsonAsync("v1/workflows/import-yaml",
            new { workflowYaml = "name: &anchor refund", agentYaml = Array.Empty<string>(), provider = "mock" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
    }

    [E2EFact]
    public async Task DraftCasPinningPublicationAuditAndRevoke()
    {
        await using var api = await fixture.StartAuthoringAsync();
        var id = Guid.NewGuid();
        var agentId = Guid.NewGuid();
        var agent = fixture.Definitions.Capabilities().Single(a => a.Name == "orders.refund-reviewer");
        var workflow = fixture.Definitions.Read("refund-parallel") with { Name = "control-" + Guid.NewGuid().ToString("N") };
        var bundle = new { workflow, agentDrafts = new[] { new { id = agentId, revision = 1L } }, provider = "mock" };
        var write = new { id, expectedRevision = 0L, definition = bundle };
        api.Authenticate("reader");
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client.PutAsJsonAsync("v1/drafts/workflows", write)).StatusCode);
        api.Authenticate();
        Assert.Equal(HttpStatusCode.Created, (await api.Client.PutAsJsonAsync("v1/drafts/agents", new { id = agentId, expectedRevision = 0, definition = agent })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await api.Client.PutAsJsonAsync("v1/drafts/workflows", write)).StatusCode);
        var observed = await api.Client.GetFromJsonAsync<JsonElement>($"v1/drafts/{id}");
        Assert.Equal(1, observed.GetProperty("draft").GetProperty("revision").GetInt64());
        var list = await api.Client.GetFromJsonAsync<JsonElement>("v1/drafts?kind=workflow");
        Assert.Contains(list.EnumerateArray(), d => d.GetProperty("id").GetGuid() == id);

        var update = new { id, expectedRevision = 1L, definition = bundle };
        var competing = await Task.WhenAll(api.Client.PutAsJsonAsync("v1/drafts/workflows", update), api.Client.PutAsJsonAsync("v1/drafts/workflows", update));
        Assert.Single(competing, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(competing, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(HttpStatusCode.OK, (await api.Client.PostAsJsonAsync($"v1/drafts/{id}/validate", new { expectedRevision = 2 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client.PostAsJsonAsync($"v1/drafts/{id}/publish", new { expectedRevision = 2 })).StatusCode);
        api.Authenticate("publisher");
        var pub = await api.Client.PostAsJsonAsync($"v1/drafts/{id}/publish", new { expectedRevision = 2 });
        Assert.True(pub.IsSuccessStatusCode, await pub.Content.ReadAsStringAsync());
        var deployment = (await pub.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deploymentId").GetGuid();
        var retry = await api.Client.PostAsJsonAsync($"v1/drafts/{id}/publish", new { expectedRevision = 2 });
        Assert.Equal(deployment, (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deploymentId").GetGuid());
        var audit = await api.Client.GetFromJsonAsync<JsonElement>("v1/audit?limit=100");
        Assert.Single(audit.EnumerateArray(), e => e.GetProperty("targetId").GetGuid() == id && e.GetProperty("action").GetString() == "draft.published");
        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.PostAsync($"v1/deployments/{deployment}/revoke", null)).StatusCode);
        var detail = await api.Client.GetFromJsonAsync<JsonElement>($"v1/deployments/{deployment}");
        Assert.False(detail.GetProperty("deployment").GetProperty("enabled").GetBoolean());
        api.Authenticate("operator");
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client.PostAsJsonAsync("v1/runs", new { runId = Guid.NewGuid(), deploymentId = deployment, budgetUsd = 0.05m, input = new { orderId = "ORD-1001" } })).StatusCode);
        api.Authenticate("editor");
        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.DeleteAsync($"v1/drafts/{id}?expectedRevision=2")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await api.Client.PutAsJsonAsync("v1/drafts/workflows", new { id, expectedRevision = 3, definition = bundle })).StatusCode);
    }

    [E2EFact]
    public async Task StaleAgentRevisionAndForeignTenantAreDenied()
    {
        await using var api = await fixture.StartAuthoringAsync();
        using var other = await fixture.NewTenantAsync();
        await using var otherApi = await fixture.StartAuthoringAsync(other);
        var agentId = Guid.NewGuid();
        var agent = fixture.Definitions.Capabilities().Single(a => a.Name == "orders.refund-reviewer");
        api.Authenticate();
        Assert.Equal(HttpStatusCode.Created, (await api.Client.PutAsJsonAsync("v1/drafts/agents", new { id = agentId, expectedRevision = 0, definition = agent })).StatusCode);
        otherApi.Authenticate();
        Assert.Equal(HttpStatusCode.NotFound, (await otherApi.Client.GetAsync($"v1/drafts/{agentId}")).StatusCode);
        var request = new { workflow = fixture.Definitions.Read("refund-parallel"), agentDrafts = new[] { new { id = agentId, revision = 1 } }, provider = "mock" };
        Assert.Equal(HttpStatusCode.Conflict, (await otherApi.Client.PostAsJsonAsync("v1/workflows/validate", request)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.Client.PutAsJsonAsync("v1/drafts/agents", new { id = agentId, expectedRevision = 1, definition = agent })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await api.Client.PostAsJsonAsync("v1/workflows/validate", request)).StatusCode);
    }
}
