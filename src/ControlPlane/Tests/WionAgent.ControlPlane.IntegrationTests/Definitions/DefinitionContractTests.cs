using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net;
using System.Text.Json;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.Tests;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Definitions;

[Collection(ControlPostgresCollection.Name)]
public sealed class DefinitionContractTests(PlatformTestPostgres postgres)
{
    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task CatalogAndImport_ValidInputs_PreserveWireContracts()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var database = await postgres.CreateEmptyAsync(deadline.Token);
        var fixture = new ControlTestDatabase(database);
        await fixture.PrepareAsync(deadline.Token);
        var tokens = ControlTestDatabase.CreateRoleTokens();
        await using var host = fixture.OpenHost(tokens);
        using var client = host.CreateClient();
        var project = ControlTestDatabase.DraftRoute(ControlTestDatabase.A1).Split("/drafts/")[0];

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens["reader"]);
        var capabilities = await Body(client.GetAsync(project + "/catalog/capabilities", deadline.Token));
        Assert.NotEmpty(capabilities.EnumerateArray());
        var workflows = await Body(client.GetAsync(project + "/catalog/workflows", deadline.Token));
        Assert.NotEmpty(workflows.EnumerateArray());
        var examples = await Body(client.GetAsync(project + "/catalog/examples", deadline.Token));
        Assert.Contains(examples.EnumerateArray(), name => name.GetString() == "refund-parallel");
        var example = await Body(client.GetAsync(project + "/catalog/examples/refund-parallel", deadline.Token));
        Assert.Equal("refund-parallel", example.GetProperty("workflow").GetProperty("name").GetString());
        await Status(client.GetAsync(project + "/catalog/examples/absent", deadline.Token), HttpStatusCode.NotFound);

        var invalidWorkflow = new
        {
            WorkflowYaml = "[",
            AgentYaml = Array.Empty<string>()
        };
        var invalidTask = new
        {
            TaskYaml = "["
        };
        await Status(client.PostAsJsonAsync(
            project + "/workflows/import-yaml", invalidWorkflow, deadline.Token), HttpStatusCode.Forbidden);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens["editor"]);
        var workflow = await Body(client.PostAsJsonAsync(
            project + "/workflows/import-yaml", invalidWorkflow, deadline.Token), HttpStatusCode.UnprocessableEntity);
        Assert.Equal("yaml_rejected", workflow.GetProperty("code").GetString());
        var task = await Body(client.PostAsJsonAsync(
            project + "/tasks/import-yaml", invalidTask, deadline.Token), HttpStatusCode.UnprocessableEntity);
        Assert.Equal("yaml_rejected", task.GetProperty("code").GetString());
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task DraftEndpoints_WorkflowAndTask_PreserveCasAndAudit()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var database = await postgres.CreateEmptyAsync(deadline.Token);
        var fixture = new ControlTestDatabase(database);
        await fixture.PrepareAsync(deadline.Token);
        var tokens = ControlTestDatabase.CreateRoleTokens();
        await using var host = fixture.OpenHost(tokens);
        using var client = host.CreateClient();
        var project = ControlTestDatabase.DraftRoute(ControlTestDatabase.A1).Split("/drafts/")[0];
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens["editor"]);
        var example = await Body(client.GetAsync(project + "/catalog/examples/refund-parallel", deadline.Token));
        var workflow = Guid.NewGuid();
        var task = Guid.NewGuid();
        var taskDefinition = new
        {
            name = "p3-map",
            apiVersion = "wionagent.io/task/v1",
            version = 1,
            kind = "transform",
            inputSchema = """{"type":"object","properties":{"value":{"type":"string"}},"required":["value"],"additionalProperties":false}""",
            outputSchema = """{"type":"object","properties":{"value":{"type":"string"}},"required":["value"],"additionalProperties":false}""",
            spec = new
            {
                copyFields = new Dictionary<string, string> { ["value"] = "value" }
            }
        };
        var workflowWrite = new
        {
            id = workflow,
            expectedRevision = 0,
            definition = example
        };
        await Status(client.PutAsJsonAsync(
            project + "/drafts/workflows", workflowWrite, deadline.Token), HttpStatusCode.Created);
        await Status(client.PutAsJsonAsync(
            project + "/drafts/workflows", workflowWrite, deadline.Token), HttpStatusCode.Conflict);
        using var taskResponse = await client.PostAsJsonAsync(
            project + "/tasks/drafts",
            new
            {
                id = task,
                expectedRevision = 0,
                definition = taskDefinition
            },
            deadline.Token);
        Assert.Equal(HttpStatusCode.Created, taskResponse.StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens["publisher"]);
        var published = await Body(client.PostAsJsonAsync(
            $"{project}/tasks/{task}/publish", new
            {
                expectedRevision = 1
            }, deadline.Token));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens["editor"]);
        var versions = await Body(client.GetAsync($"{project}/tasks/{task}/versions", deadline.Token));
        var version = Assert.Single(versions.EnumerateArray());
        Assert.Equal(published.GetProperty("versionId").GetGuid(), version.GetProperty("versionId").GetGuid());
        Assert.Equal("p3-map@1", version.GetProperty("reference").GetString());
        var allVersions = await Body(client.GetAsync(project + "/tasks", deadline.Token));
        Assert.Equal(versions.GetRawText(), allVersions.GetRawText());

        foreach (var id in new[] { workflow, task })
        {
            var route = $"{project}/drafts/{id}";
            await Status(client.DeleteAsync(route + "?expectedRevision=1", deadline.Token), HttpStatusCode.NoContent);
            var detail = await Body(client.GetAsync(route, deadline.Token));
            Assert.True(detail.GetProperty("draft").GetProperty("archived").GetBoolean());
            Assert.Equal(2, detail.GetProperty("draft").GetProperty("revision").GetInt64());
        }

        var audit = await Body(client.GetAsync(project + "/audit", deadline.Token));
        foreach (var id in new[] { workflow, task })
        {
            Assert.Equal(new[] { "draft.archived", "draft.created" }, audit.EnumerateArray()
                .Where(entry => entry.GetProperty("targetId").GetGuid() == id)
                .Select(entry => entry.GetProperty("action").GetString()));
        }
    }
}
