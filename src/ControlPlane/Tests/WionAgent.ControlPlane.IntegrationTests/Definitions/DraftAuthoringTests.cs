using System.Net.Http.Json;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.Json;
using WionAgent.ControlPlane.Tests.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Definitions;

[Collection(ControlComposeCollection.Name)]
public sealed class DraftAuthoringTests
{
    [ControlComposeFact]
    [Trait("Environment", "Compose")]
    public async Task GetOpenApi_AuthoringRoutes_DescribeProtectedContracts()
    {
        await using var api = ControlComposeFixture.OpenApi();
        using var ui = await api.Client.GetAsync("swagger/index.html");
        Assert.Equal(HttpStatusCode.OK, ui.StatusCode);
        var spec = await api.Client.GetFromJsonAsync<JsonElement>("swagger/v1/swagger.json");
        Assert.Contains(spec.GetProperty("paths").EnumerateObject(), p => p.Name.TrimEnd('/') == "/v1/organizations/{org}/projects/{project}/runs");
        Assert.True(spec.GetProperty("components").GetProperty("securitySchemes").TryGetProperty("bearer", out _));
        var path = ControlComposeFixture.SeedProject;
        api.Authenticate();
        var names = (await api.Client.GetFromJsonAsync<string[]>(path + "/catalog/examples"))!;
        Assert.Contains("order-agent-collaboration", names);
        foreach (var name in names)
        {
            var definition = await api.Client.GetFromJsonAsync<JsonElement>(path + "/catalog/examples/" + name);
            using var result = await api.Client.PostAsJsonAsync(path + "/workflows/validate", definition);
            Assert.True(result.IsSuccessStatusCode, $"Example {name}: {result.StatusCode} {await result.Content.ReadAsStringAsync()}");
        }
    }

    [ControlComposeFact]
    [Trait("Environment", "Compose")]
    public async Task ImportYaml_ValidAndInvalidDefinitions_PreservesPublicationState()
    {
        await using var api = ControlComposeFixture.OpenApi();
        api.Authenticate();
        var path = ControlComposeFixture.SeedProject;
        var yaml = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "refund-dynamic.yaml"));
        var request = new
        {
            workflowYaml = yaml,
            agentYaml = Array.Empty<string>(),
            provider = "mock"
        };
        var imported = await api.Client.PostAsJsonAsync(path + "/workflows/import-yaml", request);
        Assert.Equal(HttpStatusCode.OK, imported.StatusCode);
        var bundle = await imported.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, (await api.Client.PostAsJsonAsync(path + "/workflows/validate", bundle)).StatusCode);
        var invalid = await api.Client.PostAsJsonAsync(path + "/workflows/import-yaml",
            new
            {
                workflowYaml = "name: &anchor refund",
                agentYaml = Array.Empty<string>(),
                provider = "mock"
            });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, invalid.StatusCode);
    }

    [ControlComposeFact]
    [Trait("Environment", "Compose")]
    public async Task PublishDraft_ExactRevision_PinsAuditsAndRevokesDeployment()
    {
        await using var api = ControlComposeFixture.OpenApi();
        var id = Guid.NewGuid();
        var agentId = Guid.NewGuid();
        var path = ControlComposeFixture.SeedProject;
        api.Authenticate();
        var example = await api.Client.GetFromJsonAsync<JsonNode>(path + "/catalog/examples/refund-parallel");
        var agent = example!["agents"]![0];
        var workflow = example["workflow"]!;
        workflow["name"] = "control-" + Guid.NewGuid().ToString("N");
        var bundle = new
        {
            workflow,
            agentDrafts = new[] { new { id = agentId, revision = 1L } },
            provider = "mock"
        };
        var write = new
        {
            id,
            expectedRevision = 0L,
            definition = bundle
        };
        api.Authenticate("reader");
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client.PutAsJsonAsync(path + "/drafts/workflows", write)).StatusCode);
        api.Authenticate();
        Assert.Equal(HttpStatusCode.Created, (await api.Client.PutAsJsonAsync(path + "/drafts/agents", new
        {
            id = agentId,
            expectedRevision = 0,
            definition = agent
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await api.Client.PutAsJsonAsync(path + "/drafts/workflows", write)).StatusCode);
        var observed = await api.Client.GetFromJsonAsync<JsonElement>($"{path}/drafts/{id}");
        Assert.Equal(1, observed.GetProperty("draft").GetProperty("revision").GetInt64());
        var list = await api.Client.GetFromJsonAsync<JsonElement>(path + "/drafts?kind=workflow");
        Assert.Contains(list.EnumerateArray(), d => d.GetProperty("id").GetGuid() == id);

        var update = new
        {
            id,
            expectedRevision = 1L,
            definition = bundle
        };
        var competing = await Task.WhenAll(api.Client.PutAsJsonAsync(path + "/drafts/workflows", update), api.Client.PutAsJsonAsync(path + "/drafts/workflows", update));
        Assert.Single(competing, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(competing, r => r.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal(HttpStatusCode.OK, (await api.Client.PostAsJsonAsync($"{path}/drafts/{id}/validate", new
        {
            expectedRevision = 2
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client.PostAsJsonAsync($"{path}/drafts/{id}/publish", new
        {
            expectedRevision = 2
        })).StatusCode);
        api.Authenticate("publisher");
        var pub = await api.Client.PostAsJsonAsync($"{path}/drafts/{id}/publish", new
        {
            expectedRevision = 2
        });
        Assert.True(pub.IsSuccessStatusCode, await pub.Content.ReadAsStringAsync());
        var deployment = (await pub.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deploymentId").GetGuid();
        var retry = await api.Client.PostAsJsonAsync($"{path}/drafts/{id}/publish", new
        {
            expectedRevision = 2
        });
        Assert.Equal(deployment, (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deploymentId").GetGuid());
        var audit = await api.Client.GetFromJsonAsync<JsonElement>(path + "/audit?limit=100");
        Assert.Single(audit.EnumerateArray(), e => e.GetProperty("targetId").GetGuid() == id && e.GetProperty("action").GetString() == "draft.published");
        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.PostAsync($"{path}/deployments/{deployment}/revoke", null)).StatusCode);
        var detail = await api.Client.GetFromJsonAsync<JsonElement>($"{path}/deployments/{deployment}");
        Assert.False(detail.GetProperty("deployment").GetProperty("enabled").GetBoolean());
        api.Authenticate("operator");
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client.PostAsJsonAsync(path + "/runs", new
        {
            runId = Guid.NewGuid(),
            deploymentId = deployment,
            budgetUsd = 0.05m,
            input = new
            {
                orderId = "ORD-1001"
            }
        })).StatusCode);
        api.Authenticate("editor");
        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.DeleteAsync($"{path}/drafts/{id}?expectedRevision=2")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await api.Client.PutAsJsonAsync(path + "/drafts/workflows", new
        {
            id,
            expectedRevision = 3,
            definition = bundle
        })).StatusCode);
    }

    [ControlComposeFact]
    [Trait("Environment", "Compose")]
    public async Task PublishDraft_StaleOrForeignAgentPin_IsDenied()
    {
        await using var api = ControlComposeFixture.OpenApi();
        var path = ControlComposeFixture.SeedProject;
        await using var otherApi = ControlComposeFixture.OpenApi();
        var otherPath = await CreateAsync(otherApi, Guid.NewGuid(), Guid.NewGuid());
        api.Authenticate();
        var example = await api.Client.GetFromJsonAsync<JsonElement>(path + "/catalog/examples/refund-parallel");
        var agentId = Guid.NewGuid();
        var agent = example.GetProperty("agents")[0];
        api.Authenticate();
        Assert.Equal(HttpStatusCode.Created, (await api.Client.PutAsJsonAsync(path + "/drafts/agents", new
        {
            id = agentId,
            expectedRevision = 0,
            definition = agent
        })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherApi.Client.GetAsync($"{otherPath}/drafts/{agentId}")).StatusCode);
        var request = new
        {
            workflow = example.GetProperty("workflow"),
            agentDrafts = new[] { new { id = agentId, revision = 1 } },
            provider = "mock"
        };
        Assert.Equal(HttpStatusCode.Conflict, (await otherApi.Client.PostAsJsonAsync(otherPath + "/workflows/validate", request)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await api.Client.PutAsJsonAsync(path + "/drafts/agents", new
        {
            id = agentId,
            expectedRevision = 1,
            definition = agent
        })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await api.Client.PostAsJsonAsync(path + "/workflows/validate", request)).StatusCode);
    }
}
