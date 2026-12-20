using Temporalio.Api.Enums.V1;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class TemporalNotificationTests(ExecutionFixture fixture)
{
    [E2ETheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NativeMessageWakesDurableTimerAndRoutesDatabaseDecision(bool update)
    {
        var start = await fixture.AdmitAsync(fixture.Approval);
        var gate = await fixture.PendingApprovalAsync(start.RunId);
        await fixture.EventuallyAsync(async () => (await fixture.EngineEventsAsync(start.RunId)).Contains(EventType.TimerStarted) ? "timer" : null);
        var command = Guid.NewGuid();
        Assert.True((await fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, command, "approve", default, update)).IsSuccess);
        Assert.Equal("approved", (await fixture.TerminalAsync(start.RunId)).Result!.Outcome);
        var events = await fixture.EngineEventsAsync(start.RunId);
        Assert.Contains(update ? EventType.WorkflowExecutionUpdateAccepted : EventType.WorkflowExecutionSignaled, events);
    }

    [E2EFact]
    public async Task DispatcherOfflineQueuesStartUntilRestarted()
    {
        await fixture.StopAsync("DurableDispatch");
        try
        {
            var start = await fixture.AdmitAsync(fixture.Sequential);
            var snapshot = await fixture.Tenant.Runs.InspectAsync(start.RunId, default);
            Assert.Equal("accepted", snapshot!.Status);
            Assert.Null(snapshot.TemporalRunId);
            fixture.Start("DurableDispatch");
            ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(start.RunId), "completed", 1, 0.00184m);
        }
        finally { await fixture.StopAsync("DurableDispatch"); fixture.Start("DurableDispatch"); }
    }

    [E2EFact]
    public async Task DecisionAndNotificationSurviveDispatcherOffline()
    {
        var start = await fixture.AdmitAsync(fixture.Approval);
        var gate = await fixture.PendingApprovalAsync(start.RunId);
        await fixture.StopAsync("DurableDispatch");
        try
        {
            Assert.True((await fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, Guid.NewGuid(), "approve", default, true)).IsSuccess);
            Assert.Equal("running", (await fixture.Tenant.Runs.InspectAsync(start.RunId, default))!.Status);
            fixture.Start("DurableDispatch");
            Assert.Equal("approved", (await fixture.TerminalAsync(start.RunId)).Result!.Outcome);
        }
        finally { await fixture.StopAsync("DurableDispatch"); fixture.Start("DurableDispatch"); }
    }

    [E2EFact]
    public async Task CompetingDispatchersDoNotDuplicateWorkflowOrInference()
    {
        fixture.Start("DurableDispatchReplica");
        try
        {
            var starts = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => fixture.AdmitAsync(fixture.Sequential)));
            foreach (var start in starts)
                ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(start.RunId), "completed", 1, 0.00184m);
        }
        finally { await fixture.StopAsync("DurableDispatchReplica"); }
    }

    [E2EFact]
    public async Task SignalWithoutDatabaseDecisionCannotUnlockApproval()
    {
        var start = await fixture.AdmitAsync(fixture.Approval);
        var gate = await fixture.PendingApprovalAsync(start.RunId);
        await fixture.EventuallyAsync(async () => (await fixture.EngineEventsAsync(start.RunId)).Contains(EventType.TimerStarted) ? "timer" : null);
        await fixture.WakeWithoutDecisionAsync(start.RunId, gate.NodeId);
        await fixture.EventuallyAsync(async () => (await fixture.EngineEventsAsync(start.RunId)).Count(x => x == EventType.TimerStarted) >= 2 ? "waiting-again" : null);
        Assert.Equal("pending", (await fixture.PendingApprovalAsync(start.RunId)).State);
        Assert.True((await fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, Guid.NewGuid(), "reject", default)).IsSuccess);
        Assert.Equal("rejected", (await fixture.TerminalAsync(start.RunId)).Result!.Outcome);
    }
}