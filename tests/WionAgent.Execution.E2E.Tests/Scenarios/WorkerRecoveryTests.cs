using WionAgent.Execution.E2E.Tests.Infrastructure;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class WorkerRecoveryTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task QueuedAdmissionSurvivesOfflineWorkflowWorkerAndDuplicateCancellation()
    {
        await fixture.StopAsync("Workflow");
        try
        {
            var start = await fixture.AdmitAsync(fixture.Parallel);
            var command = Guid.NewGuid();
            Assert.True((await fixture.Tenant.Runs.CancelAsync(start.RunId, command, default)).IsSuccess);
            Assert.True((await fixture.Tenant.Runs.CancelAsync(start.RunId, command, default)).IsSuccess);
            fixture.Start("Workflow");
            ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(start.RunId), "canceled", 0, 0m);
        }
        finally { await fixture.StopAsync("Workflow"); fixture.Start("Workflow"); }
    }

    [E2EFact]
    public async Task ApprovalDecisionCommittedWhileWorkflowWorkerOfflineIsResumed()
    {
        var start = await fixture.AdmitAsync(fixture.Approval);
        var gate = await fixture.PendingApprovalAsync(start.RunId);
        await fixture.StopAsync("Workflow");
        try
        {
            Assert.True((await fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, Guid.NewGuid(), "approve", default)).IsSuccess);
        }
        finally { fixture.Start("Workflow"); }
        var result = await fixture.TerminalAsync(start.RunId);
        ExecutionFixture.AssertAccounting(result, "completed", 2, 0.00368m);
        Assert.Equal("approved", result.Result!.Outcome);
    }

    [E2ETheory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task AgentProcessKillAfterCommittedClaimsNeverCausesSecondDispatch(bool parallel, int calls)
    {
        await fixture.StopAsync("Agent");
        fixture.Start("Agent", "delay");
        try
        {
            var start = await fixture.AdmitAsync(parallel ? fixture.Parallel : fixture.Sequential);
            await fixture.EventuallyAsync(async () => await fixture.DispatchingAsync(start.RunId) == calls ? "claimed" : null, 25);
            await fixture.StopAsync("Agent"); // SIGKILL real worker, not cooperative cancellation
            fixture.Start("Agent");
            var result = await fixture.TerminalAsync(start.RunId);
            ExecutionFixture.AssertAccounting(result, "needs_reconciliation", calls, 0m, 0.00768m * calls);
        }
        finally { await fixture.StopAsync("Agent"); fixture.Start("Agent"); }
    }
}
