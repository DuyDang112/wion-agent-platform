using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Execution.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Core;
using WionAgent.Runtime.Infrastructure.Dynamic;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class StepLifecycleTests(ExecutionFixture fixture)
{
    private const string Input = """{"orderId":"ORD-1","amount":2500}""";
    private const string Output = """{"decision":"eligible","orderId":"ORD-1"}""";
    private readonly PublishedRuleFixture _rules = new(fixture);

    [E2ETheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TransactionFaultRollsBackAndRetryReplaysTheCommittedResult(bool failPreparation)
    {
        using var tenant = await fixture.NewTenantAsync();
        var (deployment, _) = await _rules.PublishAsync(tenant);
        var first = await AdmitTaskAsync(tenant, deployment);
        var output = OutputReference(first);
        var calls = 0;
        await using (var fault = await StepTransactionFault.InstallAsync(fixture.Admin, first.Scope, failPreparation))
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() => RunAsync(first, () =>
            {
                calls++;
                return Task.CompletedTask;
            }));
            Assert.Equal(PostgresErrorCodes.RaiseException, error.SqlState);
        }

        Assert.Equal(failPreparation ? 0 : 1, calls);
        await AssertStateAsync(tenant, first, "check", failPreparation ? null : "running", null);

        var retry = await NextAttemptAsync(tenant, first, 2);
        var result = await RunAsync(retry, () => Task.CompletedTask);
        Assert.Equal(new StepResult("completed", output, null, null), result);
        await AssertStateAsync(tenant, retry, "end", "completed", Output);

        var replay = await NextAttemptAsync(tenant, first, 3);
        Assert.Equal(result, await RunAsync(replay, UnexpectedExecution));
        Assert.Equal(2, Assert.Single(await tenant.Steps.ReadAsync(first.Scope.RunId, default)).Attempt);

        var changedInput = replay.Request.Start with
        {
            Input = output
        };
        var denied = await Assert.ThrowsAsync<DynamicExecutionRejectedException>(() =>
            RunAsync(replay, UnexpectedExecution, new(changedInput, replay.Scope.StepKey)));
        Assert.Equal("node_admission_denied", denied.Message);
        await AssertStateAsync(tenant, replay, "end", "completed", Output);
    }

    [E2EFact]
    public async Task SupersededAttemptCannotCommitOrReleaseItsReplacement()
    {
        using var tenant = await fixture.NewTenantAsync();
        var (deployment, _) = await _rules.PublishAsync(tenant);
        var first = await AdmitTaskAsync(tenant, deployment);
        BoundActivity? retry = null;

        var denied = await Assert.ThrowsAsync<DynamicExecutionRejectedException>(() => RunAsync(first, async () =>
        {
            await AssertStateAsync(tenant, first, "check", "running", null);
            retry = await NextAttemptAsync(tenant, first, 2);
        }));

        Assert.Equal("node_completion_denied", denied.Message);
        await first.Auth.ReleaseAsync(default);
        Assert.True((await retry!.Auth.CheckAsync(retry.Scope, default)).IsSuccess);
        var stalePrepare = await Assert.ThrowsAsync<DynamicExecutionRejectedException>(() =>
            RunAsync(first, UnexpectedExecution));
        Assert.Equal("node_admission_denied", stalePrepare.Message);
        await AssertStateAsync(tenant, first, "check", "running", null);
        Assert.Equal("completed", (await RunAsync(retry, () => Task.CompletedTask)).Status);
        await AssertStateAsync(tenant, retry, "end", "completed", Output);
    }

    [E2EFact]
    public async Task RevokedGrantAfterPreparationDeniesRelease()
    {
        using var tenant = await fixture.NewTenantAsync();
        var (deployment, version) = await _rules.PublishAsync(tenant);
        var attempt = await AdmitTaskAsync(tenant, deployment);

        var result = await RunAsync(attempt, () => _rules.RevokeAsync(tenant, version));

        Assert.Equal(new StepResult("failed", null, null, "task_release_denied"), result);
        await AssertStateAsync(tenant, attempt, null, "failed", null);
        var run = (await tenant.Runs.InspectAsync(attempt.Scope.RunId, default))!;
        ExecutionFixture.AssertAccounting(run, "failed", 0, 0);
        Assert.Equal("task_release_denied", run.Result?.ErrorCode);
        Assert.Null(await tenant.Runs.ReadAcceptedAsync(attempt.Scope.RunId, OutputReference(attempt), default));
    }

    [E2EFact]
    public async Task ExecutionCancellationLeavesThePreparedAttemptAvailableForRetry()
    {
        using var tenant = await fixture.NewTenantAsync();
        var (deployment, _) = await _rules.PublishAsync(tenant);
        var attempt = await AdmitTaskAsync(tenant, deployment);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            RunAsync(attempt, () => Task.FromCanceled(new CancellationToken(canceled: true))));

        await AssertStateAsync(tenant, attempt, "check", "running", null);
        var retry = await NextAttemptAsync(tenant, attempt, 2);
        Assert.Equal("completed", (await RunAsync(retry, () => Task.CompletedTask)).Status);
        await AssertStateAsync(tenant, retry, "end", "completed", Output);
    }

    private static async Task<BoundActivity> AdmitTaskAsync(
        TestTenant tenant,
        Guid deployment)
    {
        var admitted = await tenant.Runs.AdmitDynamicAsync(Guid.NewGuid(), deployment, 0, Input, default);
        Assert.True(admitted.IsSuccess, admitted.Error?.Code);

        var attempt = new BoundActivity(tenant, admitted.Value, Guid.NewGuid().ToString(), "check", "task");
        await attempt.BindAsync();
        return attempt;
    }

    private static async Task<BoundActivity> NextAttemptAsync(
        TestTenant tenant,
        BoundActivity previous,
        int attempt)
    {
        var run = (await tenant.Runs.InspectAsync(previous.Scope.RunId, default))!;
        var replacement = new BoundActivity(
            tenant,
            previous.Request.Start,
            run.TemporalRunId!,
            previous.Scope.StepKey,
            "task",
            attempt);
        await replacement.BindAsync();
        return replacement;
    }

    private static Task<StepResult> RunAsync(
        BoundActivity attempt,
        Func<Task> duringExecution,
        DynamicNodeRequest? request = null) =>
        new StepExecutionPipeline(attempt.Preparation, attempt.Journal).ExecuteAsync(
            request ?? attempt.Request,
            attempt.Scope,
            async (step, _) =>
            {
                Assert.True(step.Task?.IsSuccess, step.Task?.Error?.Code);
                await duringExecution();
                return new(new("completed", OutputReference(attempt), null, null), Output);
            },
            default);

    private static Task UnexpectedExecution() =>
        throw new InvalidOperationException("The committed step was executed again.");

    private static ArtifactReference OutputReference(BoundActivity attempt) =>
        JsonPayload.Reference(ExecutionIdentity.StepOutput(attempt.Scope), Output);

    private static async Task AssertStateAsync(
        TestTenant tenant,
        BoundActivity attempt,
        string? cursor,
        string? state,
        string? artifact)
    {
        var scope = attempt.Scope;
        await using var connection = await Db.OpenAsync(tenant.Db, scope.Project, default);
        await using var command = Db.Command(connection, null, scope, """
            SELECT dynamic_next FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run
            """);
        Assert.Equal(cursor, await command.ExecuteScalarAsync() as string);

        var row = await DynamicStepRows.ReadAsync(connection, null, scope, scope.StepKey, default);
        Assert.Equal(state, row?.State);
        if (state == "running")
        {
            Assert.Null(row!.Result);
        }

        var stored = await PostgresJsonArtifacts.GetAsync(
            tenant.Crypto,
            connection,
            null,
            scope.Project,
            scope.RunId,
            OutputReference(attempt).ArtifactId,
            default);
        Assert.Equal(artifact, stored?.Json);
    }
}
