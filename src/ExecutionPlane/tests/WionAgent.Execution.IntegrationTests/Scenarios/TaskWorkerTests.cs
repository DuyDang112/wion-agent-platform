using System.Diagnostics;
using System.Net;
using Npgsql;
using Temporalio.Api.Enums.V1;
using WionAgent.Execution.Tests.Infrastructure;
using WionAgent.Runtime.Infrastructure;
using Xunit;
using Xunit.Abstractions;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class TaskWorkerTests(
    ExecutionFixture fixture,
    ITestOutputHelper output)
{
    [E2EFact]
    public async Task RevokingTaskAssignmentStopsBothQueuesAndRestoringItResumesWork()
    {
        await SeedTaskPoolTemplateAsync();
        var taskOrigin = await fixture.RestartWithProbeAsync("Task", shared: true);
        using var taskProbe = new HttpClient { BaseAddress = taskOrigin, Timeout = TimeSpan.FromSeconds(2) };
        try
        {
            await WaitForReadinessAsync(taskProbe, HttpStatusCode.OK);
            Assert.Contains(
                "wionagent_worker_pool_assignments{pool=\"task\"} 1",
                await taskProbe.GetStringAsync("/metrics"));
            var tool = await fixture.AdmitAsync(fixture.HttpLookup, 0);
            ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(tool.RunId), "completed", 0, 0);
            Assert.Equal("confirmed", await fixture.ToolStateAsync(tool.RunId, "lookup"));

            await fixture.SetWorkerGrantAsync("task", false);
            await WaitForReadinessAsync(taskProbe, HttpStatusCode.ServiceUnavailable);
            var metrics = await taskProbe.GetStringAsync("/metrics");
            Assert.Contains("wionagent_worker_pool_ready{pool=\"task\"} 0", metrics);
            Assert.Contains("wionagent_worker_pool_assignments{pool=\"task\"} 0", metrics);

            var control = await fixture.AdmitAsync(fixture.Approval);
            var dispatched = await fixture.EventuallyAsync(async () =>
            {
                var run = await fixture.Tenant.Runs.InspectAsync(control.RunId, default);
                return run?.TemporalRunId is not null ? run : null;
            });
            Assert.Equal("running", dispatched.Status);
            Assert.DoesNotContain(EventType.ActivityTaskScheduled, await fixture.EngineEventsAsync(control.RunId));
            Assert.Empty(await fixture.Tenant.Approvals.ReadAsync(control.RunId, default));
            await fixture.SetWorkerGrantAsync("task", true);
            await WaitForReadinessAsync(taskProbe, HttpStatusCode.OK);
            var gate = await fixture.PendingApprovalAsync(control.RunId);
            await ApproveAsync(control.RunId, gate.NodeId, update: true);
            var result = await fixture.TerminalAsync(control.RunId);
            ExecutionFixture.AssertAccounting(result, "completed", 2, 0.00368m);
            Assert.Equal("approved", result.Result!.Outcome);
        }
        finally
        {
            await fixture.SetWorkerGrantAsync("task", true);
            await fixture.RestoreTaskWorkerAsync();
        }
    }

    [E2EFact]
    public async Task SaturatedTaskQueueDoesNotBlockControlAndWorkerDeathDoesNotResend()
    {
        await fixture.RestartWithProbeAsync("Task", projectSlots: 2);
        const string order = "ORD-DELAY";
        try
        {
            // Complete the control run's lookup before occupying every task execution slot.
            var control = await fixture.AdmitAsync(fixture.Approval);
            var review = await fixture.PendingApprovalAsync(control.RunId);
            var before = await fixture.MutationStatsAsync(order);
            var pending = await Task.WhenAll(Enumerable.Range(0, 2)
                .Select(_ => StartMutationAsync("""{"orderId":"ORD-DELAY"}""")));
            await WaitForConnectorRecordsAsync(order, before.Records + pending.Length);

            var queued = await fixture.AdmitAsync(fixture.HttpLookup, 0);
            await fixture.EventuallyAsync(async () =>
            {
                var run = await fixture.Tenant.Runs.InspectAsync(queued.RunId, default);
                return run?.TemporalRunId is not null ? run : null;
            });
            await fixture.EventuallyAsync(async () =>
            {
                var history = await fixture.EngineHistoryAsync(queued.RunId);
                return history.Events.Any(e => e.ActivityTaskScheduledEventAttributes?.ActivityId == "node:lookup")
                    ? history
                    : null;
            });

            var timer = Stopwatch.StartNew();
            await ApproveAsync(control.RunId, review.NodeId, update: true);
            Assert.Equal("approved", (await fixture.TerminalAsync(control.RunId)).Result!.Outcome);
            output.WriteLine($"Approval decision to terminal under task saturation: {timer.Elapsed.TotalMilliseconds:F0} ms.");
            Assert.Null(await fixture.ToolStateAsync(queued.RunId, "lookup"));
            foreach (var run in pending)
            {
                Assert.Equal("dispatching", await fixture.ToolStateAsync(run, "record"));
            }

            await fixture.StopAsync("Task");
            fixture.Start("Task");
            foreach (var run in pending)
            {
                ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(run), "needs_reconciliation", 0, 0);
                Assert.Equal("unknown", await fixture.ToolStateAsync(run, "record"));
            }
            Assert.Equal((before.Calls + pending.Length, before.Records + pending.Length), await fixture.MutationStatsAsync(order));
            ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(queued.RunId), "completed", 0, 0);
            Assert.Equal("confirmed", await fixture.ToolStateAsync(queued.RunId, "lookup"));
        }
        finally
        {
            await fixture.RestoreTaskWorkerAsync();
        }
    }

    [E2EFact]
    public async Task GracefulShutdownDrainsCommittedTaskAndReplacementFinalizes()
    {
        const string order = "ORD-DRAIN";
        var before = await fixture.MutationStatsAsync(order);
        try
        {
            var run = await StartMutationAsync("""{"orderId":"ORD-DRAIN"}""");
            await WaitForConnectorRecordsAsync(order, before.Records + 1);
            Assert.Equal("dispatching", await fixture.ToolStateAsync(run, "record"));

            await fixture.StopAsync("Task", graceful: true);
            Assert.Equal("confirmed", await fixture.ToolStateAsync(run, "record"));

            fixture.Start("Task");
            var terminal = await fixture.TerminalAsync(run);
            ExecutionFixture.AssertAccounting(terminal, "completed", 0, 0);
            Assert.Equal("recorded", terminal.Result!.Outcome);
            Assert.NotNull(await fixture.Tenant.Runs.ReadAcceptedAsync(run, terminal.Result.Output!, default));
            Assert.Equal((before.Calls + 1, before.Records + 1), await fixture.MutationStatsAsync(order));
        }
        finally
        {
            await fixture.RestoreTaskWorkerAsync();
        }
    }

    private async Task<Guid> StartMutationAsync(string input)
    {
        var start = await fixture.AdmitAsync(fixture.Mutation, 0, input);
        var gate = await fixture.PendingApprovalAsync(start.RunId);
        await ApproveAsync(start.RunId, gate.NodeId);
        return start.RunId;
    }

    private async Task SeedTaskPoolTemplateAsync()
    {
        await using var command = fixture.Admin.CreateCommand("""
            INSERT INTO execution.worker_pool_templates(pool,token_hash) VALUES('task',@hash)
            """);
        command.Parameters.AddWithValue("hash", ExecutionEnvironment.HashToken(fixture.Tenant.Tokens["task"]));
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    private async Task ApproveAsync(
        Guid runId,
        string nodeId,
        bool update = false)
    {
        var decision = await fixture.Tenant.Approvals.DecideAsync(
            runId,
            nodeId,
            Guid.NewGuid(),
            "approve",
            default,
            useUpdate: update);
        Assert.True(decision.IsSuccess, decision.Error?.Code);
    }

    private async Task WaitForConnectorRecordsAsync(
        string order,
        int count) =>
        await fixture.EventuallyAsync(async () =>
            (await fixture.MutationStatsAsync(order)).Records == count ? "recorded" : null);

    private async Task WaitForReadinessAsync(
        HttpClient probe,
        HttpStatusCode status) =>
        await fixture.EventuallyAsync(async () =>
        {
            try
            {
                using var response = await probe.GetAsync("/readyz");
                return response.StatusCode == status ? "ready" : null;
            }
            catch (HttpRequestException)
            {
                return null;
            }
        }, seconds: 20);
}
