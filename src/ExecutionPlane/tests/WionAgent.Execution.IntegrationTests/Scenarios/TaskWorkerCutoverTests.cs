using Temporalio.Api.Enums.V1;
using Temporalio.Common;
using Temporalio.Worker;
using WionAgent.Execution.Tests.Infrastructure;
using WionAgent.Runtime.Temporal;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class TaskWorkerCutoverTests(ExecutionFixture fixture)
{
    [E2ETheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task NativeApprovalSurvivesTaskWorkerCutover(
        bool update,
        bool rollback)
    {
        try
        {
            if (!rollback)
            {
                await fixture.StopAsync("Task");
                await SetTaskTopologyAsync(split: true);
            }
            var start = await fixture.AdmitAsync(fixture.Approval);
            var gate = await fixture.PendingApprovalAsync(start.RunId);
            var pending = await WaitForHistoryEventAsync(start.RunId, EventType.TimerStarted);

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var replayer = new WorkflowReplayer(new WorkflowReplayerOptions().AddWorkflow<DynamicWorkflow>());
            await replayer.ReplayWorkflowAsync(pending, cancellationToken: timeout.Token);
            await SetTaskTopologyAsync(split: rollback);
            await ApproveAndAssertHistoryAsync(start.RunId, gate.NodeId, update, pending, replayer, timeout.Token);
        }
        finally
        {
            await RestoreCombinedWorkerAsync();
        }
    }

    [E2EFact]
    public async Task CancellationSurvivesCutoverWhileSplitWorkflowWaitsOnApproval()
    {
        await fixture.StopAsync("Task");
        try
        {
            await SetTaskTopologyAsync(split: true);
            var start = await fixture.AdmitAsync(fixture.Approval);
            await fixture.PendingApprovalAsync(start.RunId);
            await WaitForHistoryEventAsync(start.RunId, EventType.TimerStarted);
            await fixture.StopAsync("Workflow", graceful: true);
            Assert.True((await fixture.Tenant.Runs.CancelAsync(start.RunId, Guid.NewGuid(), default)).IsSuccess);

            await SetTaskTopologyAsync(split: false);
            var terminal = await fixture.TerminalAsync(start.RunId);
            ExecutionFixture.AssertAccounting(terminal, "canceled", 2, 0.00368m);
            var canceled = await WaitForHistoryEventAsync(start.RunId, EventType.WorkflowExecutionCanceled);
            Assert.Contains(canceled.Events, e => e.EventType == EventType.WorkflowExecutionCancelRequested);

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            var replayer = new WorkflowReplayer(new WorkflowReplayerOptions().AddWorkflow<DynamicWorkflow>());
            await replayer.ReplayWorkflowAsync(canceled, cancellationToken: timeout.Token);
        }
        finally
        {
            await RestoreCombinedWorkerAsync();
        }
    }

    private async Task SetTaskTopologyAsync(bool split)
    {
        await fixture.StopAsync("Workflow", graceful: true);
        await fixture.StopAsync("TaskExecutionOnly", graceful: true);
        await fixture.StopAsync("Task", graceful: true);
        if (split)
        {
            fixture.Start("Workflow");
            fixture.Start("TaskExecutionOnly");
        }
        else
        {
            fixture.Start("Task");
        }
    }

    private async Task ApproveAndAssertHistoryAsync(
        Guid runId,
        string nodeId,
        bool update,
        WorkflowHistory pending,
        WorkflowReplayer replayer,
        CancellationToken ct)
    {
        var decision = await fixture.Tenant.Approvals.DecideAsync(
            runId,
            nodeId,
            Guid.NewGuid(),
            "approve",
            ct,
            update);
        Assert.True(decision.IsSuccess);

        var terminal = await fixture.TerminalAsync(runId);
        ExecutionFixture.AssertAccounting(terminal, "completed", 2, 0.00368m);
        Assert.Equal("approved", terminal.Result!.Outcome);
        var original = Assert.Single(pending.Events, e => e.EventType == EventType.WorkflowExecutionStarted);
        Assert.Equal(original.WorkflowExecutionStartedEventAttributes.OriginalExecutionRunId, terminal.TemporalRunId);

        var completed = await WaitForHistoryEventAsync(runId, EventType.WorkflowExecutionCompleted);
        var notification = update ? EventType.WorkflowExecutionUpdateAccepted : EventType.WorkflowExecutionSignaled;
        Assert.Contains(completed.Events, e => e.EventType == notification);
        Assert.DoesNotContain(completed.Events, e => e.ActivityTaskScheduledEventAttributes?.ActivityId == "node:fan-out");
        Assert.Equal(9, completed.Events.Count(e => e.EventType == EventType.ActivityTaskScheduled));
        await replayer.ReplayWorkflowAsync(completed, cancellationToken: ct);
    }

    private async Task RestoreCombinedWorkerAsync()
    {
        await fixture.StopAsync("Workflow");
        await fixture.StopAsync("TaskExecutionOnly");
        await fixture.RestoreTaskWorkerAsync();
    }

    private Task<WorkflowHistory> WaitForHistoryEventAsync(
        Guid runId,
        EventType type) =>
        fixture.EventuallyAsync(async () =>
        {
            var history = await fixture.EngineHistoryAsync(runId);
            return history.Events.Any(e => e.EventType == type) ? history : null;
        });
}
