using WionAgent.Execution.E2E.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class AuthorityAndReceiptTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task CursorPreventsEarlyParallelMemberAndJoinAndFencesStaleAttempt()
    {
        // No worker polls this tenant. Test the DB authority independently of the interpreter.
        using var isolated = await fixture.NewTenantAsync();
        var deployment = await fixture.PublishAsync(isolated, fixture.Definitions.Read("refund-parallel"));
        var start = (await isolated.Runs.AdmitDynamicAsync(Guid.NewGuid(), deployment, 0.05m, ExecutionFixture.Eligible, default)).Value;
        var engine = Guid.NewGuid().ToString();

        var early = new BoundActivity(isolated, start, engine, "advisor", "agent");
        await early.BindAsync();
        var denied = await early.Preparation.PrepareAsync(early.Request, early.Scope, default);
        Assert.Equal("node_admission_denied", denied.Error?.Code);
        Assert.False((await early.Artifacts.ReadAsync(early.Scope, start.Input, default)).IsSuccess);

        var lookup = new BoundActivity(isolated, start, engine, "lookup", "activity");
        await lookup.BindAsync();
        Assert.True((await lookup.Preparation.PrepareAsync(lookup.Request, lookup.Scope, default)).IsSuccess);

        var retry = new BoundActivity(isolated, start, engine, "lookup", "activity", 2);
        await retry.BindAsync();
        const string order = """{"orderId":"ORD-1001","status":"delivered","refundable":true}""";
        Assert.False((await lookup.Artifacts.SaveAsync(lookup.Scope, ExecutionIdentity.StepOutput(lookup.Scope), order, default)).IsSuccess);
        Assert.True((await retry.Preparation.PrepareAsync(retry.Request, retry.Scope, default)).IsSuccess);
        var saved = await retry.Artifacts.SaveAsync(retry.Scope, ExecutionIdentity.StepOutput(retry.Scope), order, default);
        Assert.True(saved.IsSuccess, saved.Error?.Code);
        var step = new StepResult("completed", saved.Value, null, null);
        Assert.True((await retry.Journal.CompleteAsync(retry.Scope, step, default)).IsSuccess);

        // Retry after commit returns exact committed receipt, not an extra write.
        var replay = new BoundActivity(isolated, start, engine, "lookup", "activity", 3);
        await replay.BindAsync();
        var prior = await replay.Preparation.PrepareAsync(replay.Request, replay.Scope, default);
        Assert.Equal(step, prior.Value.Existing);

        var fork = new BoundActivity(isolated, start, engine, "fan-out", "parallel");
        await fork.BindAsync();
        Assert.Equal("completed", (await fork.Graph.ExecuteAsync(fork.Request, fork.Scope, default)).Status);
        var join = new BoundActivity(isolated, start, engine, "merge", "join");
        await join.BindAsync();
        var premature = await Assert.ThrowsAsync<DynamicExecutionRejectedException>(
            () => join.Graph.ExecuteAsync(join.Request, join.Scope, default));
        Assert.Equal("join_not_ready", premature.Message);
        var permitted = new BoundActivity(isolated, start, engine, "advisor", "agent", 2);
        await permitted.BindAsync();
        Assert.True((await permitted.Preparation.PrepareAsync(permitted.Request, permitted.Scope, default)).IsSuccess);
        Assert.False((await permitted.Artifacts.ReadAsync(permitted.Scope, start.Input, default)).IsSuccess);
    }

    [E2EFact]
    public async Task SameRunIdInDifferentTenantCannotRevealOriginalResult()
    {
        var start = await fixture.AdmitAsync(fixture.Sequential);
        var terminal = await fixture.TerminalAsync(start.RunId);
        using var isolated = await fixture.NewTenantAsync();
        Assert.Null(await isolated.Runs.InspectAsync(start.RunId, default));
        Assert.Null(await isolated.Runs.ReadAcceptedAsync(start.RunId, terminal.Result!.Output!, default));

        var deployment = await fixture.PublishAsync(isolated, fixture.Definitions.Read("refund-dynamic"));
        Assert.True((await isolated.Runs.AdmitDynamicAsync(start.RunId, deployment, 0.05m, ExecutionFixture.Ineligible, default)).IsSuccess);
        Assert.Equal("accepted", (await isolated.Runs.InspectAsync(start.RunId, default))!.Status);
        Assert.Equal("completed", (await fixture.Tenant.Runs.InspectAsync(start.RunId, default))!.Status);
    }
}
