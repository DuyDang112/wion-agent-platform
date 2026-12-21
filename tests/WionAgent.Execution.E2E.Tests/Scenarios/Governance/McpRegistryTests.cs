using System.Net;
using System.Net.Http.Json;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Definitions;
using Xunit;
using static WionAgent.Execution.E2E.Tests.Scenarios.Governance.GovernanceTestApi;

namespace WionAgent.Execution.E2E.Tests.Scenarios.Governance;

[Collection(ExecutionCollection.Name)]
public sealed class McpRegistryTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task RegistryToolIsPinnedAndExecutesOnlyWithProjectGrant()
    {
        await using var platform = await fixture.StartSharedPlatformAsync(enableTasks: true);
        var api = platform.Api;
        Guid org = Guid.NewGuid(), server = Guid.NewGuid(), connection = Guid.NewGuid(), tool = Guid.NewGuid();
        var path = await CreateAsync(api, org, Guid.NewGuid());
        var sibling = await CreateAsync(api, org, Guid.NewGuid(), false);
        var mcp = path + "/mcp";
        var serverBody = new { id = server, name = "ERP", kind = "internal", endpoint = fixture.RegistryMcpEndpoint };
        await Status(api.Client.PostAsJsonAsync(mcp + "/servers", serverBody with { endpoint = "https://untrusted.invalid/mcp" }), HttpStatusCode.UnprocessableEntity);
        await Status(api.Client.PostAsJsonAsync(mcp + "/servers", serverBody), HttpStatusCode.NoContent);
        var connectionBody = new { serverId = server, authMode = "bearer", clientId = (string?)null,
            secret = "synthetic-demo-token", enabled = true, expectedRevision = 0 };
        await Status(api.Client.PutAsJsonAsync(mcp + "/connections/" + connection,
            connectionBody with { authMode = "token_exchange" }), HttpStatusCode.UnprocessableEntity);
        await Status(api.Client.PutAsJsonAsync(mcp + "/connections/" + connection, connectionBody), HttpStatusCode.NoContent);
        Assert.DoesNotContain(connectionBody.secret, await api.Client.GetStringAsync(mcp + "/connections"));
        const string inputSchema = """{"type":"object","required":["orderId"],"properties":{"orderId":{"type":"string"}},"additionalProperties":false}""";
        var toolBody = new { id = tool, connectionId = connection, name = "erp-lookup", version = 1,
            remoteName = "lookup_order", description = "Read-only ERP order lookup",
            inputSchema, outputSchema = DefaultExecutionProfile.InputSchema, authMode = "bearer" };
        await Status(api.Client.PostAsJsonAsync(sibling + "/mcp/tools", toolBody), HttpStatusCode.Conflict);
        await Status(api.Client.PostAsJsonAsync(mcp + "/tools", toolBody), HttpStatusCode.NoContent);
        var workflow = new WorkflowDefinition
        {
            Name = "registry-proof", Version = 1, Entrypoint = "lookup", InputSchema = inputSchema,
            MaxModelCalls = 1, MaxCostUsd = .05m,
            Nodes = [new() { Id = "lookup", Type = "tool", Uses = "erp-lookup@1", Next = "done" },
                new() { Id = "done", Type = "end", InputFrom = "lookup", Outcome = "completed" }]
        };
        var body = new { workflow, provider = "mock" };
        await Status(api.Client.PostAsJsonAsync(path + "/workflows/publish", body), HttpStatusCode.UnprocessableEntity);
        await Status(api.Client.PutAsJsonAsync(mcp + $"/tools/{tool}/permission", new { enabled = true, expectedRevision = 0 }), HttpStatusCode.NoContent);
        var published = await Body(api.Client.PostAsJsonAsync(path + "/workflows/publish", body));
        var dep = published.GetProperty("deploymentId").GetGuid();
        var run = Guid.NewGuid();
        await Status(api.Client.PostAsJsonAsync(path + "/runs", Run(dep, run)), HttpStatusCode.Accepted);
        Assert.Equal("completed", (await TerminalAsync(api, path, run)).GetProperty("status").GetString());
        var alias = body with { workflow = workflow with
            { Name = "registry-task-proof", Nodes = [workflow.Nodes[0] with { Type = "task" }, workflow.Nodes[1]] } };
        var task = await Body(api.Client.PostAsJsonAsync(path + "/workflows/publish", alias));
        var taskDeployment = task.GetProperty("deploymentId").GetGuid();
        var taskRun = Guid.NewGuid();
        await Status(api.Client.PostAsJsonAsync(path + "/runs", Run(taskDeployment, taskRun)), HttpStatusCode.Accepted);
        Assert.Equal("completed", (await TerminalAsync(api, path, taskRun)).GetProperty("status").GetString());
        await Status(api.Client.PutAsJsonAsync(mcp + $"/tools/{tool}/permission", new { enabled = false, expectedRevision = 1 }), HttpStatusCode.NoContent);
        await Status(api.Client.PostAsJsonAsync(path + "/workflows/publish", body), HttpStatusCode.UnprocessableEntity);
        await Status(api.Client.PostAsJsonAsync(path + "/runs", Run(taskDeployment, Guid.NewGuid())), HttpStatusCode.Forbidden);
        var denied = Guid.NewGuid();
        await Status(api.Client.PostAsJsonAsync(path + "/runs", Run(dep, denied)), HttpStatusCode.Accepted);
        Assert.NotEqual("completed", (await TerminalAsync(api, path, denied)).GetProperty("status").GetString());
    }
}
