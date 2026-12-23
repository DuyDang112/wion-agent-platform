using Temporalio.Api.Enums.V1;
using Temporalio.Worker;
using WionAgent.Execution.Tests.Infrastructure;
using WionAgent.Runtime.Temporal;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class WorkerRecoveryTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task QueuedAdmissionSurvivesOfflineTaskWorkerAndDuplicateCancellation()
    {
        await fixture.StopAsync("Task");
        try
        {
            var start = await fixture.AdmitAsync(fixture.Parallel);
            var command = Guid.NewGuid();
            Assert.True((await fixture.Tenant.Runs.CancelAsync(start.RunId, command, default)).IsSuccess);
            Assert.True((await fixture.Tenant.Runs.CancelAsync(start.RunId, command, default)).IsSuccess);
            fixture.Start("Task");
            ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(start.RunId), "canceled", 0, 0m);
        }
        finally
        {
            await fixture.RestoreTaskWorkerAsync();
        }
    }

    [E2EFact]
    public async Task ApprovalDecisionCommittedWhileTaskWorkerOfflineIsResumed()
    {
        var start = await fixture.AdmitAsync(fixture.Approval);
        var gate = await fixture.PendingApprovalAsync(start.RunId);
        await fixture.StopAsync("Task");
        try
        {
            Assert.True((await fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, Guid.NewGuid(), "approve", default)).IsSuccess);
        }
        finally
        {
            fixture.Start("Task");
        }
        var result = await fixture.TerminalAsync(start.RunId);
        ExecutionFixture.AssertAccounting(result, "completed", 2, 0.00368m);
        Assert.Equal("approved", result.Result!.Outcome);
    }

    [E2ETheory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task RetryingAgentClaimsAcrossCutoverNeverCausesSecondDispatch(
        bool parallel,
        int calls)
    {
        await fixture.StopAsync("Task");
        await fixture.StopAsync("Agent");
        try
        {
            fixture.Start("Workflow");
            fixture.Start("TaskExecutionOnly");
            fixture.Start("Agent", "delay");
            var start = await fixture.AdmitAsync(parallel ? fixture.Parallel : fixture.Sequential);
            await fixture.EventuallyAsync(
                async () => await fixture.DispatchingAsync(start.RunId) == calls ? "claimed" : null,
                25);

            await fixture.StopAsync("Agent");
            await fixture.StopAsync("Workflow", graceful: true);
            await fixture.StopAsync("TaskExecutionOnly", graceful: true);
            fixture.Start("Task");
            fixture.Start("Agent");
            var result = await fixture.TerminalAsync(start.RunId);
            ExecutionFixture.AssertAccounting(result, "needs_reconciliation", calls, 0m, 0.00768m * calls);

            var history = await fixture.EventuallyAsync(async () =>
            {
                var observed = await fixture.EngineHistoryAsync(start.RunId);
                return observed.Events.Any(e => e.EventType == EventType.WorkflowExecutionCompleted) ? observed : null;
            });
            Assert.Contains(history.Events, e => e.ActivityTaskStartedEventAttributes?.Attempt > 1);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var replayer = new WorkflowReplayer(new WorkflowReplayerOptions().AddWorkflow<DynamicWorkflow>());
            await replayer.ReplayWorkflowAsync(history, cancellationToken: timeout.Token);
        }
        finally
        {
            await fixture.StopAsync("Workflow");
            await fixture.StopAsync("TaskExecutionOnly");
            await fixture.RestoreTaskWorkerAsync();
            await fixture.StopAsync("Agent");
            fixture.Start("Agent");
        }
    }
}
