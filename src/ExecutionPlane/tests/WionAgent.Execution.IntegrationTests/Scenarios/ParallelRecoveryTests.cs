using Temporalio.Api.Enums.V1;
using Temporalio.Common;
using Temporalio.Worker;
using WionAgent.Business.OrderManagement;
using WionAgent.Execution.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Runtime.Temporal;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class ParallelRecoveryTests(ExecutionFixture fixture)
{
    [E2ETheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CombinedWorkerResumesSplitHostHistoryDuringFanOut(bool lookupSettled)
    {
        var deployment = await PublishEntrypointForkAsync();
        await fixture.StopAsync("Agent");
        await fixture.StopAsync("Task");

        try
        {
            fixture.Start("Workflow");
            if (lookupSettled)
            {
                fixture.Start("TaskExecutionOnly");
            }

            var start = await fixture.AdmitAsync(deployment);
            var duplicate = await fixture.Tenant.Runs.AdmitDynamicAsync(
                start.RunId,
                deployment,
                0.05m,
                ExecutionFixture.Eligible,
                default);
            Assert.Equal(start, duplicate.Value);
            var pending = await WaitForFanOutAsync(start.RunId, lookupSettled);
            await fixture.StopAsync("Workflow", graceful: true);
            await fixture.StopAsync("TaskExecutionOnly");
            var steps = await fixture.Tenant.Steps.ReadAsync(start.RunId, default);
            Assert.Equal(lookupSettled ? 2 : 1, steps.Count);
            Assert.Equal(0, Assert.Single(steps, step => step.NodeId == "fan-out").Attempt);
            Assert.DoesNotContain(steps, step => step.NodeId == "merge");

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var replayer = new WorkflowReplayer(new WorkflowReplayerOptions().AddWorkflow<DynamicWorkflow>());
            await replayer.ReplayWorkflowAsync(pending, cancellationToken: timeout.Token);
            fixture.Start("Task");
            fixture.Start("Agent");

            await AssertCompletedAsync(start.RunId);
        }
        finally
        {
            await fixture.StopAsync("Workflow");
            await fixture.StopAsync("TaskExecutionOnly");
            await fixture.StopAsync("Task");
            await fixture.StopAsync("Agent");
            fixture.Start("Task");
            fixture.Start("Agent");
        }
    }

    private async Task<WorkflowHistory> WaitForFanOutAsync(Guid runId, bool lookupSettled)
    {
        await fixture.EventuallyAsync(async () => (await fixture.Tenant.Runs.InspectAsync(runId, default))?.TemporalRunId);
        return await fixture.EventuallyAsync(async () =>
        {
            var history = await fixture.EngineHistoryAsync(runId);
            var lookup = history.Events.SingleOrDefault(e => e.ActivityTaskScheduledEventAttributes?.ActivityId == "node:lookup");
            if (lookup is null || !Scheduled(history, "node:advisor"))
            {
                return null;
            }

            return !lookupSettled || history.Events.Any(e => e.ActivityTaskCompletedEventAttributes?.ScheduledEventId == lookup.EventId)
                ? history
                : null;
        });
    }

    private async Task AssertCompletedAsync(Guid runId)
    {
        var terminal = await fixture.TerminalAsync(runId);
        ExecutionFixture.AssertAccounting(terminal, "completed", 1, 0.00184m);
        Assert.Equal("review-ready", terminal.Result!.Outcome);
        Assert.NotNull(await fixture.Tenant.Runs.ReadAcceptedAsync(runId, terminal.Result.Output!, default));
        var completed = await fixture.EventuallyAsync(async () =>
        {
            var history = await fixture.EngineHistoryAsync(runId);
            return history.Events.Any(e => e.EventType == EventType.WorkflowExecutionCompleted) ? history : null;
        });
        Assert.False(Scheduled(completed, "node:fan-out"));
        Assert.Single(completed.Events, e => e.ActivityTaskScheduledEventAttributes?.ActivityId == "node:merge");
        var members = completed.Events
            .Where(e => e.ActivityTaskScheduledEventAttributes?.ActivityId is "node:advisor" or "node:lookup")
            .Select(e => e.ActivityTaskScheduledEventAttributes.ActivityId);
        Assert.Equal(["node:advisor", "node:lookup"], members);
    }

    private async Task<Guid> PublishEntrypointForkAsync()
    {
        var original = fixture.Definitions.Read("refund-parallel");
        var advisor = OrderManagementModule.Advisor with
        {
            Name = "orders.parallel-recovery-advisor",
            InputSchema = OrderManagementModule.OrderInput
        };
        var workflow = original with
        {
            Name = "refund-parallel-entrypoint",
            Entrypoint = "fan-out",
            MaxModelCalls = 1,
            Nodes = original.Nodes
                .Where(node => node.Id != "reviewer")
                .Select(node => node.Id switch
                {
                    "fan-out" => node with { InputFrom = "input", Branches = ["lookup", "advisor"] },
                    "advisor" => node with { InputFrom = "input", Uses = advisor.Reference },
                    "lookup" => node with { Next = "merge" },
                    "merge" => node with
                    {
                        InputFrom = "input",
                        Mappings = node.Mappings!
                            .Select(mapping => mapping.Source == "reviewer" ? mapping with { Source = "advisor" } : mapping)
                            .ToArray()
                    },
                    _ => node
                })
                .ToArray()
        };
        return await new DefinitionPublisher(fixture.Admin).PublishAsync(
            fixture.Tenant.Scope,
            workflow,
            [.. fixture.Definitions.Capabilities(), advisor],
            "mock",
            default);
    }

    private static bool Scheduled(WorkflowHistory history, string activityId) =>
        history.Events.Any(e => e.ActivityTaskScheduledEventAttributes?.ActivityId == activityId);
}
