using Npgsql;
using WionAgent.Execution.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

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

        await fixture.StopAsync("DurableDispatch");
        WorkflowStart pending;
        try
        {
            pending = await Admit(id);
            Assert.True((await store.RevokeAsync(id, default)).IsSuccess);
        }
        finally
        {
            fixture.Start("DurableDispatch");
        }

        ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(pending.RunId), "failed", 0, 0m);
        Assert.Equal((3L, "pinned"), await fixture.ConversationStateAsync(id, pending.RunId));
        Assert.True(await ReadPointerAsync(id) == (null, null), "Revocation retained the memory pointer.");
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
    public async Task RejectedTurnPreservesPreviousAcceptedPointer()
    {
        var id = Guid.NewGuid();
        Assert.True((await For(fixture.Tenant).OpenAsync(id, fixture.Conversation, default)).IsSuccess);
        var accepted = await Admit(id);
        ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(accepted.RunId), "completed", 1, .00184m);
        var previous = await ReadPointerAsync(id);
        Assert.Equal(accepted.RunId, previous.RunId);
        Assert.NotNull(previous.Reference);

        var start = (await fixture.Tenant.Runs.AdmitDynamicAsync(
            Guid.NewGuid(),
            fixture.Conversation,
            .05m,
            """{"orderId":"test@example.com"}""",
            default,
            id)).Value;
        ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(start.RunId), "failed", 0, 0m);
        Assert.Equal((1L, "pinned"), await fixture.ConversationStateAsync(id, start.RunId));
        Assert.True(previous == await ReadPointerAsync(id), "The rejected turn changed the accepted memory pointer.");
    }

    [E2EFact]
    public async Task ExpiredConsentDeniesQueuedRecallAndNewAdmission()
    {
        var id = Guid.NewGuid();
        var store = For(fixture.Tenant);
        Assert.True((await store.OpenAsync(id, fixture.Conversation, default)).IsSuccess);
        var accepted = await Admit(id);
        ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(accepted.RunId), "completed", 1, .00184m);
        var previous = await ReadPointerAsync(id);

        await fixture.StopAsync("DurableDispatch");
        WorkflowStart pending;
        try
        {
            pending = await Admit(id);
            await ExpireAsync(id);
        }
        finally
        {
            fixture.Start("DurableDispatch");
        }

        ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(pending.RunId), "failed", 0, 0m);
        Assert.Equal((1L, "pinned"), await fixture.ConversationStateAsync(id, pending.RunId));
        Assert.True(previous == await ReadPointerAsync(id), "An expired turn changed the accepted memory pointer.");
        Assert.False((await store.OpenAsync(id, fixture.Conversation, default)).IsSuccess);

        var runId = Guid.NewGuid();
        var denied = await fixture.Tenant.Runs.AdmitDynamicAsync(
            runId,
            fixture.Conversation,
            .05m,
            ExecutionFixture.Eligible,
            default,
            id);
        Assert.Equal("conversation_admission_denied", denied.Error?.Code);
        Assert.Null(await fixture.Tenant.Runs.InspectAsync(runId, default));
    }

    private async Task ExpireAsync(Guid id)
    {
        await using var command = ConversationCommand(
            """
            UPDATE execution.agent_conversations SET expires_at=clock_timestamp()-interval '1 second'
            WHERE org=@org AND project=@project AND conversation_id=@id
            """,
            id);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    private async Task<(Guid? RunId, string? Reference)> ReadPointerAsync(Guid id)
    {
        await using var command = ConversationCommand(
            """
            SELECT latest_run_id,latest_ref FROM execution.agent_conversations
            WHERE org=@org AND project=@project AND conversation_id=@id
            """,
            id);
        await using var row = await command.ExecuteReaderAsync();
        Assert.True(await row.ReadAsync());
        return (row.IsDBNull(0) ? null : row.GetGuid(0), row.IsDBNull(1) ? null : row.GetString(1));
    }

    private NpgsqlCommand ConversationCommand(
        string sql,
        Guid id)
    {
        var command = fixture.Admin.CreateCommand(sql);
        var scope = fixture.Tenant.Scope;
        command.Parameters.AddWithValue("org", scope.OrganizationId);
        command.Parameters.AddWithValue("project", scope.ProjectId);
        command.Parameters.AddWithValue("id", id);
        return command;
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
