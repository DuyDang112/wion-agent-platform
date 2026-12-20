using System.Net;
using System.Net.Http.Json;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Definitions;
using Xunit;
using static WionAgent.Execution.E2E.Tests.Scenarios.Governance.GovernanceTestApi;

namespace WionAgent.Execution.E2E.Tests.Scenarios.Governance;

[Collection(ExecutionCollection.Name)]
public sealed class AgentModelPinTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task TwoAgentNodesUseTheirOwnPinnedRatesAndRevocationBlocksNewRun()
    {
        await using var platform = await fixture.StartSharedPlatformAsync();
        var api = platform.Api;
        var path = await CreateAsync(api, Guid.NewGuid(), Guid.NewGuid());
        var registration = new { provider = "mock", inputUsdPerToken = .000008m, outputUsdPerToken = .000009m, cachedInputUsdPerToken = 0m };
        var registered = await Body(api.Client.PostAsJsonAsync("v1/platform/model-versions", registration));
        var id = registered.GetProperty("id").GetGuid();
        var a = new CapabilityDefinition { Name = "price-a", Kind = "agent", Instruction = DefaultExecutionProfile.Instruction,
            InputSchema = DefaultExecutionProfile.InputSchema, OutputSchema = DefaultExecutionProfile.OutputSchema,
            ModelVersionId = DefaultExecutionProfile.Model };
        var b = a with { Name = "price-b", ModelVersionId = id };
        var workflow = new WorkflowDefinition
        {
            Name = "agent-model-pins", Version = 1, Entrypoint = "a", InputSchema = DefaultExecutionProfile.InputSchema,
            MaxCostUsd = .05m, MaxModelCalls = 2,
            Nodes = [new() { Id = "a", Type = "agent", Uses = a.Reference, Next = "b" },
                new() { Id = "b", Type = "agent", Uses = b.Reference, Next = "done" },
                new() { Id = "done", Type = "end", InputFrom = "b", Outcome = "completed" }]
        };
        var authoring = new { workflow, agents = new[] { a, b }, provider = "mock" };
        await Status(api.Client.PostAsJsonAsync(path + "/workflows/publish", authoring), HttpStatusCode.UnprocessableEntity);
        await GrantAsync(api, path, id);
        var dep = (await Body(api.Client.PostAsJsonAsync(path + "/workflows/publish", authoring))).GetProperty("deploymentId").GetGuid();
        var run = Guid.NewGuid();
        var body = new { runId = run, deploymentId = dep, budgetUsd = .05m,
            input = new { orderId = "ORD-1001", status = "delivered", refundable = true } };
        await Status(api.Client.PostAsJsonAsync(path + "/runs", body), HttpStatusCode.Accepted);
        var done = await TerminalAsync(api, path, run);
        Assert.Equal("completed", done.GetProperty("status").GetString());
        Assert.Equal(120 * (.00001m + .000008m) + 32 * (.00002m + .000009m), done.GetProperty("spent").GetDecimal());
        await Status(api.Client.PutAsJsonAsync(path + $"/model-entitlements/{id}", new { enabled = false, expectedRevision = 1 }), HttpStatusCode.NoContent);
        await Status(api.Client.PostAsJsonAsync(path + "/runs", body), HttpStatusCode.Accepted);
        await Status(api.Client.PostAsJsonAsync(path + "/runs", body with { runId = Guid.NewGuid() }), HttpStatusCode.Forbidden);
    }
}
