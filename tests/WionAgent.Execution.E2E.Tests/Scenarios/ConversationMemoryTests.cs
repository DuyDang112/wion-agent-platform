using System.Text.Json;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class ConversationMemoryTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task AcceptedTurnPersistsAndNextRunRecallsUnlessRevoked()
    {
        var id = Guid.NewGuid();
        var store = For(fixture.Tenant);
        Assert.True((await store.OpenAsync(id, fixture.Conversation, default)).IsSuccess);
        var first = await Admit(id);
        var a = await fixture.TerminalAsync(first.RunId);
        ExecutionFixture.AssertAccounting(a, "completed", 1, .00184m);
        Assert.Equal((1L, "saved"), await fixture.ConversationStateAsync(id, first.RunId));
        Assert.DoesNotContain("Prior accepted agent output", await Read(a));

        var second = await Admit(id);
        var b = await fixture.TerminalAsync(second.RunId);
        ExecutionFixture.AssertAccounting(b, "completed", 1, .00184m);
        Assert.Equal((2L, "saved"), await fixture.ConversationStateAsync(id, second.RunId));
        Assert.Contains("Prior accepted agent output", await Read(b));

        Assert.True((await store.RevokeAsync(id, default)).IsSuccess);
        Assert.False((await store.OpenAsync(id, fixture.Conversation, default)).IsSuccess);
        Assert.False((await fixture.Tenant.Runs.AdmitDynamicAsync(Guid.NewGuid(), fixture.Conversation,
            .05m, ExecutionFixture.Eligible, default, id)).IsSuccess);
        Assert.False((await fixture.Tenant.Runs.AdmitDynamicAsync(Guid.NewGuid(), fixture.Conversation,
            .05m, ExecutionFixture.Eligible, default)).IsSuccess);

        using var other = await fixture.NewTenantAsync();
        var otherDeployment = await fixture.PublishAsync(other, fixture.Definitions.Read("order-agent-conversation"));
        Assert.False((await other.Runs.AdmitDynamicAsync(Guid.NewGuid(), otherDeployment, .05m,
            ExecutionFixture.Eligible, default, id)).IsSuccess);
    }

    [E2EFact]
    public async Task ConcurrentTurnsPinSameRevisionOneCasWinner()
    {
        var id = Guid.NewGuid();
        Assert.True((await For(fixture.Tenant).OpenAsync(id, fixture.Conversation, default)).IsSuccess);
        await fixture.StopAsync("DurableDispatch");
        WorkflowStart a, b;
        try
        {
            a = await Admit(id);
            b = await Admit(id);
            var duplicate = await fixture.Tenant.Runs.AdmitDynamicAsync(a.RunId, fixture.Conversation, .05m,
                ExecutionFixture.Eligible, default, id);
            Assert.True(duplicate.IsSuccess);
        }
        finally { fixture.Start("DurableDispatch"); }
        ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(a.RunId), "completed", 1, .00184m);
        ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(b.RunId), "completed", 1, .00184m);
        var first = await fixture.ConversationStateAsync(id, a.RunId);
        var second = await fixture.ConversationStateAsync(id, b.RunId);
        Assert.Equal(1L, first.Revision);
        Assert.Equal(1L, second.Revision);
        Assert.Equal(new[] { "saved", "skipped" }, new[] { first.State, second.State }.Order().ToArray());
    }

    [E2EFact]
    public async Task RejectedTurnNeverAdvancesMemory()
    {
        var id = Guid.NewGuid();
        Assert.True((await For(fixture.Tenant).OpenAsync(id, fixture.Conversation, default)).IsSuccess);
        var start = (await fixture.Tenant.Runs.AdmitDynamicAsync(Guid.NewGuid(), fixture.Conversation, .05m,
            """{"orderId":"test@example.com"}""", default, id)).Value;
        ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(start.RunId), "failed", 0, 0m);
        Assert.Equal((0L, "pinned"), await fixture.ConversationStateAsync(id, start.RunId));
    }

    private static ConversationStore For(TestTenant tenant)
    {
        var env = tenant.EnvironmentFor("operator");
        return new(tenant.Db, env, new RunActivityAuthorizer(tenant.Db, env, tenant.Catalog), tenant.Catalog);
    }

    private async Task<WorkflowStart> Admit(Guid conversation)
    {
        var admitted = await fixture.Tenant.Runs.AdmitDynamicAsync(Guid.NewGuid(), fixture.Conversation,
            .05m, ExecutionFixture.Eligible, default, conversation);
        Assert.True(admitted.IsSuccess, admitted.Error?.Code);
        return admitted.Value;
    }

    private async Task<string> Read(RunSnapshot snapshot) =>
        (await fixture.Tenant.Runs.ReadAcceptedAsync(snapshot.RunId, snapshot.Result!.Output!, default))!;
}
