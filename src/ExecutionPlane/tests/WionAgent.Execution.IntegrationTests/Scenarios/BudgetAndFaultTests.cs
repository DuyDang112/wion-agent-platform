using WionAgent.Execution.Tests.Infrastructure;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class BudgetAndFaultTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task BudgetDeniesBothBranchesWithoutDispatch()
    {
        var start = await fixture.AdmitAsync(fixture.Parallel, 0.001m);
        ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(start.RunId), "failed", 0, 0m);
        var steps = await fixture.Tenant.Steps.ReadAsync(start.RunId, default);
        Assert.Contains(steps, s => s.NodeId == "merge" && s.State == "failed");
        Assert.DoesNotContain(steps, s => s.NodeId == "finished");
    }

    [E2EFact]
    public async Task ConcurrentReservationsCannotExceedSharedRunBudget()
    {
        var start = await fixture.AdmitAsync(fixture.Parallel, 0.009m);
        var result = await fixture.TerminalAsync(start.RunId);
        ExecutionFixture.AssertAccounting(result, "failed", 1, 0.00184m);
        Assert.Equal("parallel_member_failed", result.Result!.ErrorCode);
    }

    [E2ETheory]
    [InlineData("invalid-output", "failed", 0.00368, 0.0)]
    [InlineData("unknown", "needs_reconciliation", 0.0, 0.01536)]
    public async Task ParallelFaultIsAllSettledAndNotRedispatched(string fault, string status, double spent, double held)
    {
        await fixture.StopAsync("Agent");
        fixture.Start("Agent", fault);
        try
        {
            var start = await fixture.AdmitAsync(fixture.Parallel);
            var result = await fixture.TerminalAsync(start.RunId);
            ExecutionFixture.AssertAccounting(result, status, 2, (decimal)spent, (decimal)held);
            Assert.DoesNotContain(await fixture.Tenant.Steps.ReadAsync(start.RunId, default), s => s.NodeId == "finished");
        }
        finally
        {
            await fixture.StopAsync("Agent");
            fixture.Start("Agent");
        }
    }
}
