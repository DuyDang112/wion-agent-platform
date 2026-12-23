using Npgsql;
using Temporalio.Exceptions;
using WionAgent.Runtime.Abstractions.Execution;
using Temporalio.Api.Enums.V1;
using WionAgent.Execution.Tests.Infrastructure;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class TemporalNotificationTests(ExecutionFixture fixture)
{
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
            Assert.Equal("pending", await StartCommandStateAsync(start.RunId));
            var missing = await Assert.ThrowsAsync<RpcException>(() => fixture.EngineHistoryAsync(start.RunId));
            Assert.Equal(RpcException.StatusCode.NotFound, missing.Code);

            fixture.Start("DurableDispatch");
            await fixture.EventuallyAsync(async () =>
            {
                var state = await StartCommandStateAsync(start.RunId);
                return state == "sent" ? state : null;
            });
            var terminal = await fixture.TerminalAsync(start.RunId);
            ExecutionFixture.AssertAccounting(terminal, "completed", 1, 0.00184m);
            Assert.NotNull(terminal.TemporalRunId);
            Assert.NotNull(await fixture.Tenant.Runs.ReadAcceptedAsync(start.RunId, terminal.Result!.Output!, default));
            await AssertExecutionHistoryAsync(start.RunId, terminal.TemporalRunId);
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

    private async Task<string> StartCommandStateAsync(Guid runId)
    {
        await using var connection = await fixture.Admin.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            SELECT state FROM execution.outbox WHERE org=@org AND project=@project AND run_id=@run AND kind='start'
            """, connection);
        command.Parameters.AddWithValue("org", fixture.Tenant.Scope.OrganizationId);
        command.Parameters.AddWithValue("project", fixture.Tenant.Scope.ProjectId);
        command.Parameters.AddWithValue("run", runId);
        await using var row = await command.ExecuteReaderAsync();
        Assert.True(await row.ReadAsync());
        var state = row.GetString(0);
        Assert.False(await row.ReadAsync());
        return state;
    }

    private async Task AssertExecutionHistoryAsync(Guid runId, string temporalRunId)
    {
        var history = await fixture.EventuallyAsync(async () =>
        {
            var observed = await fixture.EngineHistoryAsync(runId);
            return observed.Events.Any(e => e.EventType == EventType.WorkflowExecutionCompleted) ? observed : null;
        });
        var scope = fixture.Tenant.Scope;
        Assert.Equal(ExecutionTopology.WorkflowId(scope, runId), history.Id);
        var start = Assert.Single(history.Events, e => e.EventType == EventType.WorkflowExecutionStarted);
        Assert.Equal(temporalRunId, start.WorkflowExecutionStartedEventAttributes.OriginalExecutionRunId);
        Assert.Empty(start.WorkflowExecutionStartedEventAttributes.ContinuedExecutionRunId);
        Assert.Equal("wionagent.dynamic-workflow.v4", start.WorkflowExecutionStartedEventAttributes.WorkflowType.Name);
        Assert.Equal(ExecutionTopology.Queue(scope, "wionagent.workflow.v4"),
            start.WorkflowExecutionStartedEventAttributes.TaskQueue.Name);
        var activities = history.Events
            .Where(e => e.EventType == EventType.ActivityTaskScheduled)
            .Select(e => e.ActivityTaskScheduledEventAttributes)
            .ToArray();
        AssertActivity("wionagent.load-plan.v1", "wionagent.workflow.v4", "node:$plan");
        AssertActivity("wionagent.execute-task.v1", "wionagent.task.v1", "node:lookup");
        AssertActivity("wionagent.execute-agent.v1", "wionagent.agent.v3", "node:advice");
        AssertActivity("wionagent.finish-dynamic.v1", "wionagent.workflow.v4", "node:eligible");

        void AssertActivity(string name, string queue, string id)
        {
            var activity = Assert.Single(activities, entry => entry.ActivityType.Name == name);
            Assert.Equal(ExecutionTopology.Queue(scope, queue), activity.TaskQueue.Name);
            Assert.Equal(id, activity.ActivityId);
        }
    }
}
