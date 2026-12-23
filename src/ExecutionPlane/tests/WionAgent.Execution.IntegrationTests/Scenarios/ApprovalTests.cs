using WionAgent.Execution.Tests.Infrastructure;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class ApprovalTests(ExecutionFixture fixture)
{
    [E2ETheory]
    [InlineData("approve", "approved")]
    [InlineData("reject", "rejected")]
    public async Task DurableDecisionRoutesOnlyOnce(string decision, string expected)
    {
        var start = await fixture.AdmitAsync(fixture.Approval);
        var gate = await fixture.PendingApprovalAsync(start.RunId);
        var command = Guid.NewGuid();
        Assert.True((await fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, command, decision, default)).IsSuccess);
        Assert.True((await fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, command, decision, default)).IsSuccess);
        Assert.False((await fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, command, decision == "approve" ? "reject" : "approve", default)).IsSuccess);
        var result = await fixture.TerminalAsync(start.RunId);
        ExecutionFixture.AssertAccounting(result, "completed", 2, 0.00368m);
        Assert.Equal(expected, result.Result!.Outcome);
        Assert.True((await fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, command, decision, default)).IsSuccess);
    }

    [E2EFact]
    public async Task ConcurrentOpposingDecisionsHaveSingleWinner()
    {
        var start = await fixture.AdmitAsync(fixture.Approval);
        var gate = await fixture.PendingApprovalAsync(start.RunId);
        var results = await Task.WhenAll(
            fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, Guid.NewGuid(), "approve", default),
            fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, Guid.NewGuid(), "reject", default));
        Assert.Single(results, r => r.IsSuccess);
        var terminal = await fixture.TerminalAsync(start.RunId);
        Assert.Equal(results[0].IsSuccess ? "approved" : "rejected", terminal.Result!.Outcome);
    }

    [E2EFact]
    public async Task DeadlineRoutesToExpiredAndRejectsLateDecision()
    {
        var start = await fixture.AdmitAsync(fixture.ApprovalTimeout);
        var result = await fixture.TerminalAsync(start.RunId);
        Assert.Equal("approval-timeout", result.Result!.Outcome);
        var request = Assert.Single(await fixture.Tenant.Approvals.ReadAsync(start.RunId, default));
        Assert.Equal("timeout", request.Decision);
        Assert.False((await fixture.Tenant.Approvals.DecideAsync(start.RunId, request.NodeId, Guid.NewGuid(), "approve", default)).IsSuccess);
    }

    [E2EFact]
    public async Task CancelPendingApprovalPreventsLateDecision()
    {
        var start = await fixture.AdmitAsync(fixture.Approval);
        var gate = await fixture.PendingApprovalAsync(start.RunId);
        var command = Guid.NewGuid();
        Assert.True((await fixture.Tenant.Runs.CancelAsync(start.RunId, command, default)).IsSuccess);
        Assert.False((await fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, Guid.NewGuid(), "approve", default)).IsSuccess);
        ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(start.RunId), "canceled", 2, 0.00368m);
    }
}
