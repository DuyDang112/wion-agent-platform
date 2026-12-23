using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Business.Sdk;
using WionAgent.Execution.Tests.Infrastructure;
using WionAgent.Persistence.PostgreSql.Tenancy;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Workflow.Planning;
using WionAgent.Workflow.Planning.Tasks;
using WionAgent.Workflow.Definitions;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class DeclarativePureTaskTests(ExecutionFixture fixture)
{
    private const string EligibleInput = """{"orderId":"ORD-1","amount":2500}""";
    private const string EligibleOutput = """{"decision":"eligible","orderId":"ORD-1"}""";
    private readonly PublishedRuleFixture _rules = new(fixture);

    [E2EFact]
    public async Task RulesProduceDeterministicArtifactsWithoutModelOrLegacyModule()
    {
        await fixture.RestartWithProbeAsync("Task", legacyOrderModule: false);
        try
        {
            var (deployment, _) = await _rules.PublishAsync(fixture.Tenant);
            var first = await ExecuteAsync(deployment, 2500, "eligible");
            Assert.Equal(first, await ExecuteAsync(deployment, 2500, "eligible"));
            Assert.NotEqual(first, await ExecuteAsync(deployment, 2501, "ineligible"));
        }
        finally
        {
            await fixture.RestoreTaskWorkerAsync();
        }
    }

    [E2EFact]
    public async Task RevocationAfterAdmissionPreventsEvaluation()
    {
        var tenant = fixture.Tenant;
        var (deployment, version) = await _rules.PublishAsync(tenant, "orders.pure-check-revoked");
        WorkflowStart start;
        await fixture.StopAsync("Task");
        try
        {
            start = await fixture.AdmitAsync(deployment, 0, EligibleInput);
            await _rules.RevokeAsync(tenant, version);
        }
        finally
        {
            await fixture.RestoreTaskWorkerAsync();
        }

        var run = await fixture.TerminalAsync(start.RunId);
        ExecutionFixture.AssertAccounting(run, "failed", 0, 0);
        Assert.Equal("task_pin_denied", run.Result?.ErrorCode);
        Assert.Null(run.Result?.Output);
        var step = Assert.Single(await tenant.Steps.ReadAsync(start.RunId, default));
        Assert.Equal("failed", step.State);
        Assert.Equal(version, step.CapabilityVersionId);
    }

    [E2EFact]
    public async Task RevocationAfterEvaluationLeavesNoArtifactOrAcceptedOutput()
    {
        using var tenant = await fixture.NewTenantAsync();
        var (deployment, version) = await _rules.PublishAsync(tenant);
        var (activity, task) = await PrepareRuleAsync(tenant, deployment);
        var output = Output(task);

        await _rules.RevokeAsync(tenant, version);
        var released = await activity.Journal.CompleteAsync(activity.Scope, output, default, task, EligibleOutput);
        Assert.True(released.IsSuccess, released.Error?.Code);
        Assert.Equal(new StepResult("failed", null, null, "task_release_denied"), released.Value);
        var runId = activity.Scope.RunId;
        var run = (await tenant.Runs.InspectAsync(runId, default))!;
        ExecutionFixture.AssertAccounting(run, "failed", 0, 0);
        Assert.Equal("task_release_denied", run.Result?.ErrorCode);
        Assert.Null(await tenant.Runs.ReadAcceptedAsync(runId, output.Output!, default));
        Assert.Equal("failed", Assert.Single(await tenant.Steps.ReadAsync(runId, default)).State);
        Assert.Null(await ReadArtifactAsync(tenant, task.Request.Scope, output.Output!));
    }

    [E2EFact]
    public async Task CancellationAfterEvaluationPreventsArtifactAndCursorCommit()
    {
        using var tenant = await fixture.NewTenantAsync();
        var (deployment, _) = await _rules.PublishAsync(tenant);
        var (activity, task) = await PrepareRuleAsync(tenant, deployment);
        var output = Output(task);
        var runId = activity.Scope.RunId;
        Assert.True((await tenant.Runs.CancelAsync(runId, Guid.NewGuid(), default)).IsSuccess);

        var released = await activity.Journal.CompleteAsync(activity.Scope, output, default, task, EligibleOutput);

        Assert.Equal("node_completion_denied", released.Error?.Code);
        var run = (await tenant.Runs.InspectAsync(runId, default))!;
        ExecutionFixture.AssertAccounting(run, "cancel_requested", 0, 0);
        Assert.Null(run.Result);
        Assert.Equal("running", Assert.Single(await tenant.Steps.ReadAsync(runId, default)).State);
        Assert.Null(await ReadArtifactAsync(tenant, task.Request.Scope, output.Output!));
    }

    [E2ETheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyCurrentAttemptCanCommitAndRetryReadsTheDurableResult(bool artifactSavedByEarlierAttempt)
    {
        using var tenant = await fixture.NewTenantAsync();
        var (deployment, _) = await _rules.PublishAsync(tenant);
        var engine = Guid.NewGuid().ToString();
        var (activity, task) = await PrepareRuleAsync(tenant, deployment, engine);
        var start = activity.Request.Start;
        var output = Output(task);
        if (artifactSavedByEarlierAttempt)
        {
            var legacy = await activity.Artifacts.SaveAsync(activity.Scope, output.Output!.ArtifactId, EligibleOutput, default);
            Assert.True(legacy.IsSuccess, legacy.Error?.Code);
            Assert.Equal(output.Output, legacy.Value);
        }

        var nextAttempt = new BoundActivity(tenant, start, engine, "check", "task", 2);
        var replacement = await PrepareRuleAsync(nextAttempt);

        var stale = await activity.Journal.CompleteAsync(activity.Scope, output, default, task, EligibleOutput);
        Assert.Equal("node_completion_denied", stale.Error?.Code);
        var invalid = await nextAttempt.Journal.CompleteAsync(
            nextAttempt.Scope,
            output,
            default,
            replacement,
            """{"decision":true,"orderId":"ORD-1"}""");
        Assert.Equal("node_completion_denied", invalid.Error?.Code);
        Assert.Equal(
            artifactSavedByEarlierAttempt ? EligibleOutput : null,
            (await ReadArtifactAsync(tenant, task.Request.Scope, output.Output!))?.Json);
        var uncommitted = Assert.Single(await tenant.Steps.ReadAsync(start.RunId, default));
        Assert.Equal("running", uncommitted.State);
        Assert.Equal(2, uncommitted.Attempt);

        var released = await nextAttempt.Journal.CompleteAsync(nextAttempt.Scope, output, default, replacement, EligibleOutput);
        Assert.True(released.IsSuccess, released.Error?.Code);
        Assert.Equal(output, released.Value);
        Assert.Equal(EligibleOutput, (await ReadArtifactAsync(tenant, nextAttempt.Scope, output.Output!))?.Json);

        var replay = new BoundActivity(tenant, start, engine, "check", "task", 3);
        await replay.BindAsync();
        var prior = await replay.Preparation.PrepareAsync(replay.Request, replay.Scope, default);
        Assert.True(prior.IsSuccess, prior.Error?.Code);
        Assert.Equal(output, prior.Value.Existing);
        Assert.Null(prior.Value.Task);
        var committed = Assert.Single(await tenant.Steps.ReadAsync(start.RunId, default));
        Assert.Equal("completed", committed.State);
        Assert.Equal(2, committed.Attempt);

        await AssertAcceptedAsync(tenant, start, engine, output.Output!);
    }

    private static async Task AssertAcceptedAsync(TestTenant tenant, WorkflowStart start, string engine, ArtifactReference expected)
    {
        var finish = new BoundActivity(tenant, start, engine, "end", "end");
        await finish.BindAsync();
        var finalizer = new DynamicRunFinalizer(tenant.Db, tenant.Crypto, tenant.Catalog, finish.Auth);
        var terminal = await finalizer.FinishAsync(finish.Request, finish.Scope, default);
        Assert.True(terminal.IsSuccess, terminal.Error?.Code);
        Assert.Equal(EligibleOutput, await tenant.Runs.ReadAcceptedAsync(start.RunId, expected, default));
    }

    private static async Task<PreparedTask> PrepareRuleAsync(BoundActivity activity)
    {
        await activity.BindAsync();
        var prepared = await activity.Preparation.PrepareAsync(activity.Request, activity.Scope, default);
        Assert.True(prepared.IsSuccess, prepared.Error?.Code);
        Assert.True(prepared.Value.Task?.IsSuccess, prepared.Value.Task?.Error?.Code);
        return prepared.Value.Task!.Value;
    }

    private static async Task<(BoundActivity Activity, PreparedTask Task)> PrepareRuleAsync(
        TestTenant tenant,
        Guid deployment,
        string? engine = null)
    {
        var admitted = await tenant.Runs.AdmitDynamicAsync(Guid.NewGuid(), deployment, 0, EligibleInput, default);
        Assert.True(admitted.IsSuccess, admitted.Error?.Code);
        var activity = new BoundActivity(tenant, admitted.Value, engine ?? Guid.NewGuid().ToString(), "check", "task");
        return (activity, await PrepareRuleAsync(activity));
    }

    private static StepResult Output(PreparedTask task) =>
        new("completed", JsonPayload.Reference(ExecutionIdentity.StepOutput(task.Request.Scope), EligibleOutput), null, null);

    private static async Task<PostgresJsonArtifacts.ArtifactRow?> ReadArtifactAsync(
        TestTenant tenant,
        ExecutionScope scope,
        ArtifactReference reference)
    {
        await using var connection = await ScopedPostgresConnection.OpenAsync(tenant.Db, tenant.Scope, default);
        return await PostgresJsonArtifacts.GetAsync(
            tenant.Crypto,
            connection,
            null,
            tenant.Scope,
            scope.RunId,
            reference.ArtifactId,
            default);
    }

    private async Task<string> ExecuteAsync(Guid deployment, int amount, string decision)
    {
        var tenant = fixture.Tenant;
        var input = JsonSerializer.Serialize(new
        {
            orderId = "ORD-1",
            amount
        });
        var start = await fixture.AdmitAsync(deployment, 0, input);
        var replay = await tenant.Runs.AdmitDynamicAsync(start.RunId, deployment, 0, input, default);
        Assert.True(replay.IsSuccess, replay.Error?.Code);
        Assert.Equal(start.Input, replay.Value.Input);

        var run = await fixture.TerminalAsync(start.RunId);
        ExecutionFixture.AssertAccounting(run, "completed", 0, 0);
        var output = await tenant.Runs.ReadAcceptedAsync(start.RunId, run.Result!.Output!, default);
        Assert.NotNull(output);
        using var document = JsonDocument.Parse(output);
        Assert.Equal(decision, document.RootElement.GetProperty("decision").GetString());
        Assert.Equal("ORD-1", document.RootElement.GetProperty("orderId").GetString());
        return output;
    }

}

internal sealed class PublishedRuleFixture(ExecutionFixture fixture)
{
    internal async Task<(Guid Deployment, Guid Version)> PublishAsync(
        TestTenant tenant,
        string name = "orders.pure-check")
    {
        var definition = RuleDefinition(name);
        var capability = TaskDefinitionCompiler.Normalize(definition);
        var version = DefinitionContent.Pin(capability).Id;
        var workflow = new WorkflowBuilder(name, 1, definition.InputSchema, "check")
            .Budget(0, 0)
            .Task("check", definition.Reference, "input", "end")
            .End("end", "check", "completed")
            .Build();

        await using var connection = await ScopedPostgresConnection.OpenAsync(fixture.Admin, tenant.Scope, default);
        await using var transaction = await connection.BeginTransactionAsync();
        await DeclarativeTaskStore.LockProjectAsync(connection, transaction, tenant.Scope, true, default);
        await DefinitionPublisher.PublishCapabilityInTransactionAsync(connection, transaction, tenant.Scope, capability, default);

        // Seed the published registry state through the same schema used by the task authoring API.
        await using var insert = new NpgsqlCommand("""
            INSERT INTO control.drafts(org,project,id,kind,name,body,published_revision)
                VALUES(@org,@project,@draft,'task',@name,@body,1);
            INSERT INTO execution.task_versions(org,project,capability_version,task_id,draft_revision,kind)
                VALUES(@org,@project,@version,@draft,1,'rule');
            INSERT INTO execution.task_permissions(org,project,capability_version,enabled,revision)
                VALUES(@org,@project,@version,true,2);
            """, connection, transaction);
        BindTask(insert, tenant, version);
        insert.Parameters.AddWithValue("draft", Guid.NewGuid());
        insert.Parameters.AddWithValue("name", definition.Name);
        insert.Parameters.AddWithValue("body", JsonSerializer.Serialize(definition));
        await insert.ExecuteNonQueryAsync();

        var deployment = await new DefinitionPublisher(fixture.Admin).PublishInTransactionAsync(
            connection, transaction, tenant.Scope, workflow, [capability], "mock", default);
        await transaction.CommitAsync();
        return (deployment, version);
    }

    internal async Task RevokeAsync(TestTenant tenant, Guid version)
    {
        await using var connection = await ScopedPostgresConnection.OpenAsync(fixture.Admin, tenant.Scope, default);
        await using var transaction = await connection.BeginTransactionAsync();
        await DeclarativeTaskStore.LockProjectAsync(connection, transaction, tenant.Scope, true, default);
        await using var update = new NpgsqlCommand("""
            UPDATE execution.task_permissions SET enabled=false,revision=revision+1
            WHERE org=@org AND project=@project AND capability_version=@version AND revision=2
            """, connection, transaction);
        BindTask(update, tenant, version);
        Assert.Equal(1, await update.ExecuteNonQueryAsync());
        await transaction.CommitAsync();
    }

    private static void BindTask(NpgsqlCommand command, TestTenant tenant, Guid version)
    {
        command.Parameters.AddWithValue("org", tenant.Scope.OrganizationId);
        command.Parameters.AddWithValue("project", tenant.Scope.ProjectId);
        command.Parameters.AddWithValue("version", version);
    }

    private static TaskDefinition RuleDefinition(string name)
    {
        const string inputSchema = """{"type":"object","required":["orderId","amount"],"properties":{"orderId":{"type":"string"},"amount":{"type":"integer"}},"additionalProperties":false}""";
        const string outputSchema = """{"type":"object","required":["orderId","decision"],"properties":{"orderId":{"type":"string"},"decision":{"type":"string"}},"additionalProperties":false}""";
        return new TaskDefinition
        {
            ApiVersion = TaskDefinition.Version1,
            Name = name,
            Kind = "rule",
            Version = 1,
            InputSchema = inputSchema,
            OutputSchema = outputSchema,
            Spec = new()
            {
                Expression = new()
                {
                    Field = "amount",
                    Operator = "lessThanOrEqual",
                    Value = JsonSerializer.SerializeToElement(2500)
                },
                CopyFields = new()
                {
                    ["orderId"] = "orderId"
                },
                OnTrue = new()
                {
                    ["decision"] = JsonSerializer.SerializeToElement("eligible")
                },
                OnFalse = new()
                {
                    ["decision"] = JsonSerializer.SerializeToElement("ineligible")
                }
            }
        };
    }
}
