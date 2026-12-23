using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Execution.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class AuthorityAndReceiptTests(ExecutionFixture fixture)
{
    private const string OrderOutput = """{"orderId":"ORD-1001","status":"delivered","refundable":true}""";

    [E2EFact]
    public async Task TaskCredentialCannotBindWorkflowActivityOnTaskQueue()
    {
        using var tenant = await fixture.NewTenantAsync();
        var deployment = await fixture.PublishAsync(tenant, fixture.Definitions.Read("refund-dynamic"));
        var admission = await tenant.Runs.AdmitDynamicAsync(
            Guid.NewGuid(), deployment, 0.05m, ExecutionFixture.Eligible, default);
        Assert.True(admission.IsSuccess, admission.Error?.Code);
        var start = admission.Value;
        var scope = DynamicExecution.Scope(start, DynamicExecution.PlanStep);
        var authorizer = new RunActivityAuthorizer(tenant.Db, tenant.EnvironmentFor("task"), tenant.Catalog);
        var binding = new ActivityBinding(
            scope,
            "default",
            ExecutionTopology.WorkflowId(tenant.Scope, start.RunId),
            Guid.NewGuid().ToString(),
            DynamicExecution.ActivityId(DynamicExecution.PlanStep),
            DynamicExecution.PlanActivity,
            ExecutionTopology.Queue(tenant.Scope, ExecutionTopology.TaskQueue),
            false)
        {
            WorkflowType = DynamicExecution.WorkflowType
        };

        Assert.False((await authorizer.BindAsync(binding, default)).IsSuccess);
        var run = (await tenant.Runs.InspectAsync(start.RunId, default))!;
        Assert.Equal("accepted", run.Status);
        Assert.Null(run.TemporalRunId);

        await using var connection = await fixture.Admin.OpenConnectionAsync();
        await using var leases = new NpgsqlCommand("""
            SELECT count(*) FROM execution.activity_leases WHERE org=@org AND project=@project AND run_id=@run
            """, connection);
        leases.Parameters.AddWithValue("org", tenant.Scope.OrganizationId);
        leases.Parameters.AddWithValue("project", tenant.Scope.ProjectId);
        leases.Parameters.AddWithValue("run", start.RunId);
        Assert.Equal(0L, await leases.ExecuteScalarAsync());
    }

    [E2EFact]
    public async Task JoinRejectsSubstitutedReceiptInputAndPrioritizesUncertainOutcome()
    {
        using var tenant = await fixture.NewTenantAsync();
        var start = await AdmitLookupAsync(tenant, Guid.NewGuid());
        var engine = Guid.NewGuid().ToString();
        var (lookup, prepared) = await PrepareLookupAsync(tenant, start, engine);
        var output = await SaveLookupOutputAsync(lookup);
        Assert.True((await lookup.Journal.CompleteAsync(lookup.Scope, output, default, prepared)).IsSuccess);
        await RecordMemberOutcomeAsync(tenant, start, engine, "advisor", "failed");
        await RecordMemberOutcomeAsync(tenant, start, engine, "reviewer", "needs_reconciliation");

        await SetReviewerInputAsync(start, output.Output! with
        {
            ArtifactId = Guid.NewGuid()
        });
        var earlyJoin = new BoundActivity(tenant, start, engine, "merge", "join");
        await earlyJoin.BindAsync();
        var denied = await Assert.ThrowsAsync<DynamicExecutionRejectedException>(
            () => earlyJoin.Graph.ExecuteAsync(earlyJoin.Request, earlyJoin.Scope, default));
        Assert.Equal("join_not_ready", denied.Message);
        Assert.DoesNotContain(await tenant.Steps.ReadAsync(start.RunId, default), s => s.NodeId == "merge");
        Assert.Equal("running", (await tenant.Runs.InspectAsync(start.RunId, default))!.Status);

        await SetReviewerInputAsync(start, output.Output!);
        var join = new BoundActivity(tenant, start, engine, "merge", "join", 2);
        await join.BindAsync();
        var result = await join.Graph.ExecuteAsync(join.Request, join.Scope, default);
        Assert.Equal("parallel_outcome_unknown", result.ErrorCode);
        var terminal = (await tenant.Runs.InspectAsync(start.RunId, default))!;
        Assert.Equal("needs_reconciliation", terminal.Status);
        Assert.Null(terminal.Result!.Output);
    }

    [E2EFact]
    public async Task CursorPreventsEarlyParallelMemberAndJoinAndFencesStaleAttempt()
    {
        // No worker polls this tenant. Test the DB authority independently of the interpreter.
        using var isolated = await fixture.NewTenantAsync();
        var deployment = await fixture.PublishAsync(isolated, fixture.Definitions.Read("refund-parallel"));
        var start = (await isolated.Runs.AdmitDynamicAsync(Guid.NewGuid(), deployment, 0.05m, ExecutionFixture.Eligible, default)).Value;
        var engine = Guid.NewGuid().ToString();

        var early = new BoundActivity(isolated, start, engine, "advisor", "agent");
        Assert.False((await early.TryBindAsync("unregistered-workflow-type")).IsSuccess);
        await early.BindAsync();
        var denied = await early.Preparation.PrepareAsync(early.Request, early.Scope, default);
        Assert.Equal("node_admission_denied", denied.Error?.Code);
        Assert.False((await early.Artifacts.ReadAsync(early.Scope, start.Input, default)).IsSuccess);

        var (lookup, prepared) = await PrepareLookupAsync(isolated, start, engine);
        var (retry, replacement) = await PrepareLookupAsync(isolated, start, engine, 2);
        Assert.False((await lookup.Artifacts.SaveAsync(
            lookup.Scope,
            ExecutionIdentity.StepOutput(lookup.Scope),
            OrderOutput,
            default)).IsSuccess);
        var step = await SaveLookupOutputAsync(retry);
        Assert.Equal("node_completion_denied",
            (await lookup.Journal.CompleteAsync(lookup.Scope, step, default, prepared)).Error?.Code);
        Assert.Equal("node_completion_denied",
            (await retry.Journal.CompleteAsync(retry.Scope, step, default, prepared)).Error?.Code);
        var running = Assert.Single(await isolated.Steps.ReadAsync(start.RunId, default));
        Assert.Equal("running", running.State);
        Assert.Equal(2, running.Attempt);
        Assert.True((await retry.Journal.CompleteAsync(retry.Scope, step, default, replacement)).IsSuccess);

        // Retry after commit returns exact committed receipt, not an extra write.
        var replay = new BoundActivity(isolated, start, engine, "lookup", "task", 3);
        await replay.BindAsync();
        var prior = await replay.Preparation.PrepareAsync(replay.Request, replay.Scope, default);
        Assert.Equal(step, prior.Value.Existing);
        Assert.Null(prior.Value.Task);

        var fork = new BoundActivity(isolated, start, engine, "fan-out", "join");
        Assert.False((await fork.TryBindAsync()).IsSuccess);
        var activation = Assert.Single(await isolated.Steps.ReadAsync(start.RunId, default), step => step.NodeId == "fan-out");
        Assert.Equal(0, activation.Attempt);
        Assert.Equal("completed", activation.State);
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
    public async Task PreparedTaskCannotReleaseWhenDurableInputReferenceDiffers()
    {
        using var tenant = await fixture.NewTenantAsync();
        var start = await AdmitLookupAsync(tenant, Guid.NewGuid());
        var (activity, prepared) = await PrepareLookupAsync(tenant, start, Guid.NewGuid().ToString());
        var result = await SaveLookupOutputAsync(activity);

        // Simulate a conflicting durable input reference while keeping its content digest identical.
        await using var connection = await fixture.Admin.OpenConnectionAsync();
        await using var update = new NpgsqlCommand("""
            UPDATE execution.step_executions SET input_ref=@input
            WHERE org=@org AND project=@project AND run_id=@run AND node_id='lookup'
            """, connection);
        update.Parameters.AddWithValue("org", tenant.Scope.OrganizationId);
        update.Parameters.AddWithValue("project", tenant.Scope.ProjectId);
        update.Parameters.AddWithValue("run", start.RunId);
        update.Parameters.AddWithValue("input", JsonSerializer.Serialize(start.Input with
        {
            ArtifactId = Guid.NewGuid()
        }));
        Assert.Equal(1, await update.ExecuteNonQueryAsync());

        Assert.Equal("node_completion_denied",
            (await activity.Journal.CompleteAsync(activity.Scope, result, default, prepared)).Error?.Code);
        Assert.Equal("running", Assert.Single(await tenant.Steps.ReadAsync(start.RunId, default)).State);
        Assert.Null(await tenant.Runs.ReadAcceptedAsync(start.RunId, result.Output!, default));
    }

    [E2EFact]
    public async Task PreparedTaskCannotReleaseInAnotherProjectWithTheSameRunId()
    {
        using var original = await fixture.NewTenantAsync();
        using var other = await fixture.NewTenantAsync();
        var runId = Guid.NewGuid();
        var first = await AdmitLookupAsync(original, runId);
        var second = await AdmitLookupAsync(other, runId);
        var (_, foreign) = await PrepareLookupAsync(original, first, Guid.NewGuid().ToString());
        var (activity, local) = await PrepareLookupAsync(other, second, Guid.NewGuid().ToString());
        var result = await SaveLookupOutputAsync(activity);
        Assert.Equal(foreign.Pin, local.Pin);

        Assert.Equal("node_completion_denied",
            (await activity.Journal.CompleteAsync(activity.Scope, result, default, foreign)).Error?.Code);
        Assert.Equal("running", Assert.Single(await other.Steps.ReadAsync(runId, default)).State);
        Assert.True((await activity.Journal.CompleteAsync(activity.Scope, result, default, local)).IsSuccess);
        var released = await other.Steps.ReadAsync(runId, default);
        Assert.Equal("completed", Assert.Single(released, step => step.NodeId == "lookup").State);
        Assert.Equal(0, Assert.Single(released, step => step.NodeId == "fan-out").Attempt);
        Assert.Equal("running", Assert.Single(await original.Steps.ReadAsync(runId, default)).State);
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

    private async Task<WorkflowStart> AdmitLookupAsync(TestTenant tenant, Guid runId)
    {
        var deployment = await fixture.PublishAsync(tenant, fixture.Definitions.Read("refund-parallel"));
        return (await tenant.Runs.AdmitDynamicAsync(runId, deployment, 0.05m, ExecutionFixture.Eligible, default)).Value;
    }

    private static async Task RecordMemberOutcomeAsync(
        TestTenant tenant,
        WorkflowStart start,
        string engine,
        string member,
        string status)
    {
        var activity = new BoundActivity(tenant, start, engine, member, "agent");
        await activity.BindAsync();
        Assert.True((await activity.Preparation.PrepareAsync(activity.Request, activity.Scope, default)).IsSuccess);
        var outcome = new StepResult(status, null, null, "test_outcome");
        Assert.True((await activity.Journal.CompleteAsync(activity.Scope, outcome, default)).IsSuccess);
    }

    private async Task SetReviewerInputAsync(WorkflowStart start, ArtifactReference input)
    {
        await using var connection = await fixture.Admin.OpenConnectionAsync();
        await using var update = new NpgsqlCommand("""
            UPDATE execution.step_executions SET input_ref=@input
            WHERE org=@org AND project=@project AND run_id=@run AND node_id='reviewer'
            """, connection);
        update.Parameters.AddWithValue("org", start.Scope.OrganizationId);
        update.Parameters.AddWithValue("project", start.Scope.ProjectId);
        update.Parameters.AddWithValue("run", start.RunId);
        update.Parameters.AddWithValue("input", JsonSerializer.Serialize(input));
        Assert.Equal(1, await update.ExecuteNonQueryAsync());
    }

    private static async Task<(BoundActivity Activity, PreparedTask Task)> PrepareLookupAsync(
        TestTenant tenant,
        WorkflowStart start,
        string engine,
        int attempt = 1)
    {
        var activity = new BoundActivity(tenant, start, engine, "lookup", "task", attempt);
        await activity.BindAsync();
        var prepared = await activity.Preparation.PrepareAsync(activity.Request, activity.Scope, default);
        Assert.True(prepared.IsSuccess, prepared.Error?.Code);
        Assert.True(prepared.Value.Task?.IsSuccess, prepared.Value.Task?.Error?.Code);
        return (activity, prepared.Value.Task!.Value);
    }

    private static async Task<StepResult> SaveLookupOutputAsync(BoundActivity activity)
    {
        var saved = await activity.Artifacts.SaveAsync(
            activity.Scope,
            ExecutionIdentity.StepOutput(activity.Scope),
            OrderOutput,
            default);
        Assert.True(saved.IsSuccess, saved.Error?.Code);
        return new("completed", saved.Value, null, null);
    }
}
