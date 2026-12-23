using WionAgent.Execution.Tests.Infrastructure;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class ConnectorTests(ExecutionFixture fixture)
{
    [E2ETheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RegisteredConnectorReturnsVerifiedArtifact(bool mcp)
    {
        var start = await fixture.AdmitAsync(mcp ? fixture.McpLookup : fixture.HttpLookup, 0);
        var result = await fixture.TerminalAsync(start.RunId);
        ExecutionFixture.AssertAccounting(result, "completed", 0, 0);
        Assert.Equal("confirmed", await fixture.ToolStateAsync(start.RunId, "lookup"));
        Assert.NotNull(result.Result!.Output);
    }

    [E2ETheory]
    [InlineData("approve", "recorded", true)]
    [InlineData("reject", "rejected", false)]
    public async Task OnlyApprovedMutationSendsOnce(string decision, string outcome, bool shouldSend)
    {
        var order = "ORD-" + Guid.NewGuid().ToString("N");
        var start = await fixture.AdmitAsync(fixture.Mutation, 0, $$"""{"orderId":"{{order}}"}""");
        var gate = await fixture.PendingApprovalAsync(start.RunId);
        Assert.Equal((0, 0), await fixture.MutationStatsAsync(order));
        var command = Guid.NewGuid();
        Assert.True((await fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, command, decision, default, useUpdate: true)).IsSuccess);
        Assert.True((await fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, command, decision, default, useUpdate: true)).IsSuccess);
        var result = await fixture.TerminalAsync(start.RunId);
        Assert.True(result.Status == "completed", result.Result?.ErrorCode ?? result.Status);
        Assert.Equal(outcome, result.Result!.Outcome);
        Assert.Equal(shouldSend ? (1, 1) : (0, 0), await fixture.MutationStatsAsync(order));
    }

    [E2EFact]
    public async Task MutationOptInDisabledEvenAfterValidApproval()
    {
        await fixture.StopAsync("Task");
        fixture.Start("Task", mutations: false);
        try
        {
            var order = "ORD-" + Guid.NewGuid().ToString("N");
            var start = await fixture.AdmitAsync(fixture.Mutation, 0, $$"""{"orderId":"{{order}}"}""");
            var gate = await fixture.PendingApprovalAsync(start.RunId);
            Assert.True((await fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, Guid.NewGuid(), "approve", default)).IsSuccess);
            Assert.Equal("failed", (await fixture.TerminalAsync(start.RunId)).Status);
            Assert.Equal((0, 0), await fixture.MutationStatsAsync(order));
        }
        finally { await fixture.StopAsync("Task"); fixture.Start("Task"); }
    }

    [E2EFact]
    public async Task UnknownRemoteOutcomeIsNeverRetried()
    {
        var start = await fixture.AdmitAsync(fixture.Mutation, 0, """{"orderId":"ORD-UNKNOWN"}""");
        var gate = await fixture.PendingApprovalAsync(start.RunId);
        Assert.True((await fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, Guid.NewGuid(), "approve", default)).IsSuccess);
        Assert.Equal("needs_reconciliation", (await fixture.TerminalAsync(start.RunId)).Status);
        Assert.Equal("unknown", await fixture.ToolStateAsync(start.RunId, "record"));
        Assert.Equal((1, 1), await fixture.MutationStatsAsync("ORD-UNKNOWN"));
    }

    [E2EFact]
    public async Task KillToolWorkerAfterRemoteReceiptNeverResendsMutation()
    {
        var before = await fixture.MutationStatsAsync("ORD-DELAY");
        var start = await fixture.AdmitAsync(fixture.Mutation, 0, """{"orderId":"ORD-DELAY"}""");
        var gate = await fixture.PendingApprovalAsync(start.RunId);
        Assert.True((await fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, Guid.NewGuid(), "approve", default)).IsSuccess);
        await fixture.EventuallyAsync(async () => (await fixture.MutationStatsAsync("ORD-DELAY")).Records == before.Records + 1 ? "recorded" : null);
        await fixture.StopAsync("Task");
        fixture.Start("Task", mutations: false);
        try
        {
            Assert.Equal("needs_reconciliation", (await fixture.TerminalAsync(start.RunId)).Status);
            Assert.Equal((before.Calls + 1, before.Records + 1), await fixture.MutationStatsAsync("ORD-DELAY"));
        }
        finally { await fixture.StopAsync("Task"); fixture.Start("Task"); }
    }

    [E2EFact]
    public async Task OperatorAttestationDoesNotRetryOrRewriteUnknownMutation()
    {
        var start = await fixture.AdmitAsync(fixture.Mutation, 0, """{"orderId":"ORD-RECONCILE"}""");
        var gate = await fixture.PendingApprovalAsync(start.RunId);
        Assert.True((await fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, Guid.NewGuid(), "approve", default)).IsSuccess);
        Assert.Equal("needs_reconciliation", (await fixture.TerminalAsync(start.RunId)).Status);
        Assert.Equal((1, 1), await fixture.MutationStatsAsync("ORD-RECONCILE"));
        var tenant = fixture.Tenant;
        var env = tenant.EnvironmentFor("operator");
        var auth = new WionAgent.Runtime.Infrastructure.RunActivityAuthorizer(tenant.Db, env, tenant.Catalog);
        var store = new WionAgent.Runtime.Infrastructure.ToolReconciliationStore(tenant.Db, env, auth);
        var proof = "synthetic-demo-record-" + start.RunId.ToString("N");
        await fixture.EventuallyAsync(async () =>
            (await store.RecordAsync(start.RunId, "record", "confirmed_effect", proof, default)).IsSuccess ? "recorded" : null);
        Assert.True((await store.RecordAsync(start.RunId, "record", "confirmed_effect", proof, default)).IsSuccess);
        Assert.False((await store.RecordAsync(start.RunId, "record", "no_effect", proof, default)).IsSuccess);
        var projection = new WionAgent.Runtime.Infrastructure.ToolCallProjectionReader(tenant.Db, env, auth);
        Assert.Equal("confirmed_effect", Assert.Single(await projection.ReadAsync(start.RunId, default), x => x.NodeId == "record").ReconciledOutcome);
        Assert.DoesNotContain(await projection.ReadAsync(null, default), x => x.RunId == start.RunId && x.NodeId == "record");
        Assert.Equal("unknown", await fixture.ToolStateAsync(start.RunId, "record"));
        Assert.Equal("needs_reconciliation", (await fixture.TerminalAsync(start.RunId)).Status);
    }

    [E2EFact]
    public async Task CancellationDuringRemoteMutationRetainsUnknownReceipt()
    {
        var start = await fixture.AdmitAsync(fixture.Mutation, 0, """{"orderId":"ORD-CANCEL"}""");
        var gate = await fixture.PendingApprovalAsync(start.RunId);
        Assert.True((await fixture.Tenant.Approvals.DecideAsync(start.RunId, gate.NodeId, Guid.NewGuid(), "approve", default)).IsSuccess);
        await fixture.EventuallyAsync(async () => (await fixture.MutationStatsAsync("ORD-CANCEL")).Records == 1 ? "recorded" : null);
        Assert.True((await fixture.Tenant.Runs.CancelAsync(start.RunId, Guid.NewGuid(), default)).IsSuccess);
        Assert.Equal("needs_reconciliation", (await fixture.TerminalAsync(start.RunId)).Status);
        Assert.Equal((1, 1), await fixture.MutationStatsAsync("ORD-CANCEL"));
    }
}
