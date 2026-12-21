using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using WionAgent.Workflow.Definitions;
using Xunit;
using static WionAgent.Execution.E2E.Tests.Scenarios.Governance.GovernanceTestApi;

namespace WionAgent.Execution.E2E.Tests.Scenarios.Governance;

[Collection(ExecutionCollection.Name)]
public sealed class TaskRegistryTests(ExecutionFixture fixture)
{
    private const string Input = """{"type":"object","required":["orderId"],"properties":{"orderId":{"type":"string"}},"additionalProperties":false}""";
    private const string Output = """{"type":"object","required":["status"],"properties":{"status":{"type":"string"}},"additionalProperties":false}""";

    [E2EFact]
    public async Task ConnectionTaskAndPermissionUseExactScopedVersionsAndCas()
    {
        await using var platform = await fixture.StartSharedPlatformAsync(workers: false, enableTasks: true);
        var api = platform.Api;
        var org = Guid.NewGuid();
        var path = await CreateAsync(api, org, Guid.NewGuid());
        var sibling = await CreateAsync(api, org, Guid.NewGuid(), createOrg: false);
        var origin = new Uri(fixture.RegistryMcpEndpoint).GetLeftPart(UriPartial.Authority);
        var operation = new HttpOperationDefinition
        {
            Name = "orders.lookup", Version = 1, Method = "GET", PathTemplate = "/orders/{orderId}",
            RequiredPathParameters = ["orderId"], InputSchema = Input, OutputSchema = Output,
            ReadOnly = true, TimeoutSeconds = 5
        };
        var request = new HttpConnectionDefinition
        {
            ApiVersion = HttpConnectionDefinition.Version1, Kind = "http", Name = "erp", Version = 1, Origin = origin,
            Authentication = new() { Type = "bearer", CredentialRef = "erp-test" }, Operations = [operation]
        };
        await Status(api.Client.PostAsJsonAsync(path + "/connections", request with { Origin = "https://example.invalid" }), HttpStatusCode.Forbidden);
        var registered = await Body(api.Client.PostAsJsonAsync(path + "/connections", request), HttpStatusCode.OK);
        var id = registered.GetProperty("connectionId").GetGuid();
        var version = registered.GetProperty("connectionVersionId").GetGuid();
        await Status(api.Client.PostAsJsonAsync(path + "/connections", request with
        {
            Authentication = new() { Type = "none" }
        }), HttpStatusCode.Conflict);

        var credentialPath = $"/connections/{id}/credential";
        var credential = new { connectionVersionId = version, expectedRevision = 1, secret = "test-only-http-token" };
        await Status(api.Client.PutAsJsonAsync(path + "/members", new { subject = "local:publisher", role = "publisher" }), HttpStatusCode.NoContent);
        api.Authenticate("publisher");
        await Status(api.Client.PutAsJsonAsync(path + credentialPath, credential), HttpStatusCode.Forbidden);
        api.Authenticate("platform-admin");
        await Status(api.Client.PutAsJsonAsync(sibling + credentialPath, credential), HttpStatusCode.NotFound);
        var rotated = await Body(api.Client.PutAsJsonAsync(path + credentialPath, credential), HttpStatusCode.OK);
        Assert.Equal(2, rotated.GetProperty("revision").GetInt64());
        await Status(api.Client.PutAsJsonAsync(path + credentialPath, credential), HttpStatusCode.Conflict);
        var connections = await api.Client.GetStringAsync(path + "/connections");
        Assert.DoesNotContain("test-only-http-token", connections);
        Assert.Contains("\"hasCredential\":true", connections);

        var definition = new TaskDefinition
        {
            ApiVersion = TaskDefinition.Version1, Name = "orders.lookup", Version = 2, Kind = "http",
            InputSchema = Input, OutputSchema = Output,
            Spec = new()
            {
                ConnectionRef = "erp@1", OperationRef = "orders.lookup@1",
                PathParameters = new() { ["orderId"] = "orderId" }
            }
        };
        await Status(api.Client.PostAsJsonAsync(sibling + "/tasks/validate", definition), HttpStatusCode.UnprocessableEntity);
        var collision = Guid.NewGuid();
        await Status(api.Client.PostAsJsonAsync(path + "/tasks/drafts",
            new { id = collision, expectedRevision = 0, definition = definition with { Version = 1 } }), HttpStatusCode.Created);
        await Status(api.Client.PostAsJsonAsync(path + $"/tasks/{collision}/publish", new { expectedRevision = 1 }), HttpStatusCode.Conflict);
        var draft = Guid.NewGuid();
        await Status(api.Client.PostAsJsonAsync(path + "/tasks/drafts", new { id = draft, expectedRevision = 0, definition }), HttpStatusCode.Created);
        var publish = path + $"/tasks/{draft}/publish";
        await Status(api.Client.PostAsJsonAsync(publish, new { expectedRevision = 2 }), HttpStatusCode.Conflict);
        var task = await Body(api.Client.PostAsJsonAsync(publish, new { expectedRevision = 1 }), HttpStatusCode.OK);
        var taskVersion = task.GetProperty("versionId").GetGuid();
        var list = await api.Client.GetFromJsonAsync<JsonElement>(path + $"/tasks/{draft}/versions");
        Assert.Equal(taskVersion, Assert.Single(list.EnumerateArray()).GetProperty("versionId").GetGuid());

        var workflow = new
        {
            workflow = new WorkflowDefinition
            {
                Name = "task-registry-check", Entrypoint = "lookup", InputSchema = Input, MaxModelCalls = 0, MaxCostUsd = 0,
                Nodes = [new() { Id = "lookup", Type = "task", Uses = "orders.lookup@2", Next = "end" },
                    new() { Id = "end", Type = "end", InputFrom = "lookup", Outcome = "completed" }]
            },
            taskVersions = new[] { new { versionId = taskVersion, digest = task.GetProperty("digest").GetString() } },
            provider = "mock"
        };
        await Status(api.Client.PostAsJsonAsync(path + "/workflows/validate", workflow), HttpStatusCode.UnprocessableEntity);
        var permission = $"/tasks/versions/{taskVersion}/permission";
        var grant = new { enabled = true, expectedRevision = 1 };
        await Status(api.Client.PutAsJsonAsync(sibling + permission, grant), HttpStatusCode.Conflict);
        await Status(api.Client.PutAsJsonAsync(path + permission, grant), HttpStatusCode.OK);
        await Status(api.Client.PutAsJsonAsync(path + permission, grant), HttpStatusCode.Conflict);
        await Status(api.Client.PostAsJsonAsync(sibling + "/workflows/validate", workflow), HttpStatusCode.UnprocessableEntity);
        var preview = await Body(api.Client.PostAsJsonAsync(path + "/workflows/validate", workflow), HttpStatusCode.OK);
        Assert.Equal("dag-v3", preview.GetProperty("compilerVersion").GetString());
        await Status(api.Client.PostAsJsonAsync(path + "/workflows/publish", workflow), HttpStatusCode.UnprocessableEntity);
        await Status(api.Client.PutAsJsonAsync(path + $"/connections/{id}/state", new { enabled = false, expectedRevision = 2 }), HttpStatusCode.OK);
        await Status(api.Client.PostAsJsonAsync(path + "/workflows/validate", workflow), HttpStatusCode.UnprocessableEntity);
    }

}
