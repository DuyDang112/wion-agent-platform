using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Workflow.Definitions;
using System.Text.Json;
using System.Diagnostics;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.Runtime.Infrastructure;

public sealed record RunSnapshot(Guid RunId, string Status, decimal Limit, decimal Reserved, decimal Spent, bool Blocked,
    WorkflowExecutionResult? Result, long ModelCalls)
{
    public string? TemporalRunId
    {
        get; init;
    }
    public long Revision
    {
        get; init;
    }
}

/// <summary>Admission, accepted artifact publication, cancellation intent and durable run projection.</summary>
public sealed partial class PostgresRunStore(NpgsqlDataSource db, ArtifactCrypto crypto, PublishedCatalog catalog,
    RunActivityAuthorizer auth, ExecutionEnvironment environment) : IWorkflowAdmissionReader
{
    public Task<Result<WorkflowStart>> AdmitDynamicAsync(
        Guid runId, Guid deploymentId, decimal budget, string inputJson, CancellationToken ct, Guid? conversationId = null) =>
        BootstrapProviderProfiles.IsProfile(deploymentId)
            ? Task.FromResult(RuntimeErrors.Fail<WorkflowStart>("dynamic_deployment_required"))
            : AdmitDeploymentAsync(runId, budget, deploymentId, inputJson, conversationId, ct);

    private async Task<Result<WorkflowStart>> AdmitDeploymentAsync(
        Guid runId, decimal budget, Guid deployment, string? inputJson, Guid? conversationId, CancellationToken ct)
    {
        if (runId == Guid.Empty || deployment == Guid.Empty || budget < 0 ||
            budget > 100 || decimal.Round(budget, 8) != budget)
            return RuntimeErrors.Fail<WorkflowStart>("admission_invalid");
        var project = environment.Scope;
        await using var c = await Db.OpenAsync(db, project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await auth.CredentialAsync(c, tx, project, "operator", ct))
            return RuntimeErrors.Fail<WorkflowStart>("admission_denied", ErrorKind.Forbidden);
        var settings = await ProjectExecutionPolicy.ReadAsync(c, tx, project, true, ct);
        if (settings is null)
            return RuntimeErrors.Fail<WorkflowStart>("project_settings_missing", ErrorKind.Forbidden);
        var pin = await catalog.ReadAsync(c, tx, project, deployment, ct);
        if (!pin.IsSuccess)
            return Result<WorkflowStart>.Failure(pin.Error!);
        var plan = pin.Value.Manifest.Plan;
        if (plan is null || (inputJson is null || !JsonPayload.IsValid(inputJson) ||
            !BoundedObjectSchema.Validate(inputJson, plan.InputSchema) || budget > plan.MaxCostUsd))
            return RuntimeErrors.Fail<WorkflowStart>("dynamic_admission_invalid");
        if (plan.Nodes.Any(n => n.ConversationMemory) != conversationId.HasValue || conversationId == Guid.Empty)
            return RuntimeErrors.Fail<WorkflowStart>("conversation_binding_required", ErrorKind.Forbidden);
        var jsonInput = inputJson!;
        var reference = JsonPayload.Reference(ExecutionIdentity.RunInput(runId), jsonInput);
        var start = new WorkflowStart(project, runId, deployment, reference, null, new(null, null))
        {
            Dynamic = true,
            WorkflowType = pin.Value.Manifest.WorkflowType
        };
        var fork = ParallelActivation.ForkAt(plan, plan.Entrypoint);
        var fingerprint = PublishedCatalog.Digest(JsonSerializer.Serialize(new
        {
            start.Scope,
            start.RunId,
            start.DeploymentId,
            start.Input,
            Budget = budget.ToString("0.00000000", System.Globalization.CultureInfo.InvariantCulture),
            ManifestDigest = pin.Value.Digest
        }));
        if (conversationId is { } cid)
            fingerprint = PublishedCatalog.Digest(fingerprint + ":" + cid.ToString("N"));
        await using (var existing = Db.Command(c, tx, project, runId,
            "SELECT admission_fingerprint FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run"))
        {
            if (await existing.ExecuteScalarAsync(ct) is string previous)
                return previous == fingerprint ? Result<WorkflowStart>.Success(start)
                    : RuntimeErrors.Fail<WorkflowStart>("run_admission_conflict", ErrorKind.Conflict);
        }
        if (!await DeclarativeTaskStore.AllowsWorkflowAsync(c, tx, project, plan, ct))
            return RuntimeErrors.Fail<WorkflowStart>("task_permission_denied", ErrorKind.Forbidden);
        foreach (var route in pin.Value.AgentRoutes())
            if (!settings.Allows(route.Model.Provider) ||
                !await ModelRegistry.EnabledAsync(c, tx, project, route.Manifest.ModelVersionId, ct) ||
                !await ModelRegistry.ProviderEnabledAsync(c, tx, project, route.Model.Provider, ct))
                return RuntimeErrors.Fail<WorkflowStart>("project_model_denied", ErrorKind.Forbidden);
        if (!settings.AdmissionsEnabled || budget > settings.MaxRunBudget ||
            (!settings.Mutations && !pin.Value.Manifest.SideEffectsDisabled))
            return RuntimeErrors.Fail<WorkflowStart>("project_policy_denied", ErrorKind.Forbidden);
        await using (var count = Db.Command(c, tx, project, runId,
            "SELECT count(*) FROM execution.runs WHERE org=@org AND project=@project AND status IN ('accepted','running','cancel_requested')"))
            if ((long)(await count.ExecuteScalarAsync(ct))! >= settings.MaxActive)
                return RuntimeErrors.Fail<WorkflowStart>("project_concurrency_limit", ErrorKind.Conflict);
        bool inserted;
        await using (var insert = Db.Command(c, tx, project, runId, """
            INSERT INTO execution.runs(org,project,run_id,deployment_id,manifest_digest,admission_fingerprint,status,budget_limit,start_json,dynamic_next,trace_parent)
            SELECT @org,@project,@run,@deployment,@manifest,@fingerprint,'accepted',@limit,@start,NULLIF(@cursor,''),NULLIF(@trace,'')
            WHERE EXISTS(SELECT 1 FROM execution.deployment_access WHERE org=@org AND project=@project AND deployment_id=@deployment AND enabled)
            ON CONFLICT DO NOTHING
            """, ("deployment", deployment), ("manifest", pin.Value.Digest), ("fingerprint", fingerprint), ("limit", budget), ("start", JsonSerializer.Serialize(start)), ("cursor", fork?.Next ?? plan.Entrypoint), ("trace", Activity.Current is { IdFormat: ActivityIdFormat.W3C } trace ? trace.Id ?? "" : "")))
        {
            inserted = await insert.ExecuteNonQueryAsync(ct) == 1;
        }
        await using (var check = Db.Command(c, tx, project, runId, "SELECT admission_fingerprint FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run FOR UPDATE"))
        {
            var existing = (string?)await check.ExecuteScalarAsync(ct);
            if (existing is null)
                return RuntimeErrors.Fail<WorkflowStart>("deployment_disabled", ErrorKind.Forbidden);
            if (existing != fingerprint)
                return RuntimeErrors.Fail<WorkflowStart>("run_admission_conflict", ErrorKind.Conflict);
        }
        if (!inserted)
        {
            return Result<WorkflowStart>.Success(start);
        }
        if (conversationId is { } conversation &&
            !await ConversationMemory.BindAsync(c, tx, project, runId, deployment, conversation, ct))
            return RuntimeErrors.Fail<WorkflowStart>("conversation_admission_denied", ErrorKind.Forbidden);
        var input = await PostgresJsonArtifacts.PutAsync(crypto, c, tx, project, runId, reference, "input", jsonInput, ct);
        if (!input.IsSuccess)
            return Result<WorkflowStart>.Failure(input.Error!);
        if (fork is not null)
        {
            await ParallelActivation.WriteAsync(c, tx, project, runId, fork, null, reference, ct);
        }
        await using (var insert = Db.Command(c, tx, project, runId, """
            INSERT INTO execution.outbox(org,project,run_id,command_id,kind,sequence_no)
            VALUES(@org,@project,@run,@command,'start',0) ON CONFLICT DO NOTHING
            """, ("command", ExecutionIdentity.Derive(runId, "outbox:start"))))
            await insert.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return Result<WorkflowStart>.Success(start);
    }

}
