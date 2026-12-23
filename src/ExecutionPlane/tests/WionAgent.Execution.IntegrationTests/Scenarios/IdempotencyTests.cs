using WionAgent.Execution.Tests.Infrastructure;
using WionAgent.Workflow.Planning;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class IdempotencyTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task ConcurrentDuplicateAdmissionExecutesOnlyOnce()
    {
        var id = Guid.NewGuid();
        var starts = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            fixture.Tenant.Runs.AdmitDynamicAsync(id, fixture.Parallel, 0.05m, ExecutionFixture.Eligible, default)));
        Assert.All(starts, result => Assert.True(result.IsSuccess, result.Error?.Code));
        Assert.All(starts, result => Assert.Equal(starts[0].Value, result.Value));

        var terminal = await fixture.TerminalAsync(id);
        ExecutionFixture.AssertAccounting(terminal, "completed", 2, 0.00368m);
        var replay = await fixture.Tenant.Runs.AdmitDynamicAsync(id, fixture.Parallel, 0.05m, ExecutionFixture.Eligible, default);
        Assert.True(replay.IsSuccess);
        Assert.Equal(starts[0].Value, replay.Value);
        var repeated = await fixture.TerminalAsync(id);
        Assert.Equal(terminal.Result, repeated.Result);
        Assert.Equal(terminal.ModelCalls, repeated.ModelCalls);
    }

    [E2EFact]
    public async Task SameRunRejectsChangedDeploymentInputAndBudget()
    {
        var start = await fixture.AdmitAsync(fixture.Sequential);
        var changed = await Task.WhenAll(
            fixture.Tenant.Runs.AdmitDynamicAsync(start.RunId, fixture.Reviewer, 0.05m, ExecutionFixture.Eligible, default),
            fixture.Tenant.Runs.AdmitDynamicAsync(start.RunId, fixture.Sequential, 0.05m, ExecutionFixture.Ineligible, default),
            fixture.Tenant.Runs.AdmitDynamicAsync(start.RunId, fixture.Sequential, 0.06m, ExecutionFixture.Eligible, default));
        Assert.All(changed, x => Assert.Equal("run_admission_conflict", x.Error?.Code));
        ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(start.RunId), "completed", 1, 0.00184m);
    }

    [E2EFact]
    public async Task PublishedDefinitionIsImmutableAndRepublishIsStable()
    {
        var graph = fixture.Definitions.Read("refund-parallel");
        Assert.Equal(fixture.Parallel, await fixture.PublishAsync(fixture.Tenant, graph));
        var changed = graph with
        {
            Nodes = graph.Nodes.Select(n => n.Type == "end" ? n with { Outcome = "changed" } : n).ToArray()
        };
        await Assert.ThrowsAsync<DefinitionException>(() => fixture.PublishAsync(fixture.Tenant, changed));
    }
}
