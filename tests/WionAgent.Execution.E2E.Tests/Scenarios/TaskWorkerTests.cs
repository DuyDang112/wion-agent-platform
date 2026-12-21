using System.Net;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class TaskWorkerTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task RevokingToolAssignmentMarksOnlyToolPoolUnavailableAndControlContinues()
    {
        var origin = await fixture.StartConsolidatedWorkerAsync();
        using var probe = new HttpClient { BaseAddress = origin, Timeout = TimeSpan.FromSeconds(2) };
        try
        {
            await WaitForReadinessAsync(HttpStatusCode.OK);
            var tool = await fixture.AdmitAsync(fixture.HttpLookup, 0);
            ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(tool.RunId), "completed", 0, 0);
            Assert.Equal("confirmed", await fixture.ToolStateAsync(tool.RunId, "lookup"));

            await fixture.SetWorkerGrantAsync("tool", false);
            await WaitForReadinessAsync(HttpStatusCode.ServiceUnavailable);
            var metrics = await probe.GetStringAsync("/metrics");
            Assert.Contains("wionagent_worker_pool_ready{pool=\"tool\"} 0", metrics);
            Assert.Contains("wionagent_worker_pool_assignments{pool=\"tool\"} 0", metrics);
            Assert.Contains("wionagent_worker_pool_ready{pool=\"workflow\"} 1", metrics);
            Assert.Contains("wionagent_worker_pool_ready{pool=\"activity\"} 1", metrics);
            var control = await fixture.AdmitAsync(fixture.Approval);
            var gate = await fixture.PendingApprovalAsync(control.RunId);
            Assert.True((await fixture.Tenant.Approvals.DecideAsync(control.RunId, gate.NodeId,
                Guid.NewGuid(), "approve", default, useUpdate: true)).IsSuccess);
            var result = await fixture.TerminalAsync(control.RunId);
            ExecutionFixture.AssertAccounting(result, "completed", 2, 0.00368m);
            Assert.Equal("approved", result.Result!.Outcome);

            await fixture.SetWorkerGrantAsync("tool", true);
            await WaitForReadinessAsync(HttpStatusCode.OK);
        }
        finally
        {
            await fixture.SetWorkerGrantAsync("tool", true);
            await fixture.RestoreDedicatedWorkersAsync();
        }

        async Task WaitForReadinessAsync(HttpStatusCode status) =>
            await fixture.EventuallyAsync(async () =>
            {
                try
                {
                    using var response = await probe.GetAsync("/readyz");
                    return response.StatusCode == status ? "ready" : null;
                }
                catch (HttpRequestException) { return null; }
            }, seconds: 20);
    }

    [E2EFact]
    public async Task SaturatedToolPoolDoesNotBlockControlAndWorkerDeathDoesNotResend()
    {
        await fixture.StartConsolidatedWorkerAsync(projectSlots: 2);
        const string order = "ORD-DELAY";
        try
        {
            var before = await fixture.MutationStatsAsync(order);
            var pending = await Task.WhenAll(Enumerable.Range(0, 2).Select(async _ =>
            {
                var request = await fixture.AdmitAsync(fixture.Mutation, 0, """{"orderId":"ORD-DELAY"}""");
                var gate = await fixture.PendingApprovalAsync(request.RunId);
                Assert.True((await fixture.Tenant.Approvals.DecideAsync(request.RunId, gate.NodeId,
                    Guid.NewGuid(), "approve", default)).IsSuccess);
                return request.RunId;
            }));
            await fixture.EventuallyAsync(async () =>
                (await fixture.MutationStatsAsync(order)).Records == before.Records + pending.Length ? "recorded" : null);

            var control = await fixture.AdmitAsync(fixture.Approval);
            var review = await fixture.PendingApprovalAsync(control.RunId);
            Assert.True((await fixture.Tenant.Approvals.DecideAsync(control.RunId, review.NodeId,
                Guid.NewGuid(), "approve", default, useUpdate: true)).IsSuccess);
            Assert.Equal("approved", (await fixture.TerminalAsync(control.RunId)).Result!.Outcome);
            foreach (var run in pending) Assert.Equal("dispatching", await fixture.ToolStateAsync(run, "record"));

            await fixture.StopAsync("Task");
            fixture.Start("Task");
            foreach (var run in pending)
            {
                ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(run), "needs_reconciliation", 0, 0);
                Assert.Equal("unknown", await fixture.ToolStateAsync(run, "record"));
            }
            Assert.Equal((before.Calls + pending.Length, before.Records + pending.Length), await fixture.MutationStatsAsync(order));
        }
        finally
        {
            await fixture.RestoreDedicatedWorkersAsync();
        }
    }
}
