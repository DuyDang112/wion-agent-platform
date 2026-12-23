using WionAgent.Runtime.Abstractions.Dynamic;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>
/// Binds and verifies the database lease for one activity-scoped execution attempt.
/// </summary>
public sealed class RunActivityAuthorizer(
    NpgsqlDataSource db,
    ExecutionEnvironment environment,
    PublishedCatalog? catalog = null) : IRunActivityAuthorizer
{
    private BoundActivityContext? _bound;

    internal string? BoundActivityType => _bound?.Binding.ActivityType;

    internal bool RequiresPureTaskGrant => _bound?.RequiresPureTaskGrant == true;

    internal bool RequiresStepReleasePolicyLock => _bound?.RequiresStepReleasePolicyLock == true;

    internal string ManifestDigest => _bound?.ManifestDigest ?? "";

    internal bool IsBoundTo(ExecutionScope scope) => _bound?.Scope == scope;

    public async Task<Result<BoundActivityContext>> BindAsync(
        ActivityBinding binding,
        CancellationToken ct)
    {
        var scope = binding.Scope;
        if (_bound is not null || catalog is null ||
            scope.Project != environment.Scope || !DynamicExecution.IsScope(scope) ||
            BootstrapProviderProfiles.IsProfile(scope.DeploymentId) ||
            binding.WorkflowId != ExecutionTopology.WorkflowId(scope.Project, scope.RunId) ||
            string.IsNullOrWhiteSpace(binding.WorkflowRunId))
        {
            return Denied<BoundActivityContext>();
        }

        await using var connection = await Db.OpenAsync(db, scope.Project, ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (!await CredentialAsync(connection, transaction, scope.Project, environment.Pool, ct))
        {
            return Denied<BoundActivityContext>();
        }

        var digest = await RunActivityBindingStore.ReadDigestAsync(connection, transaction, scope, ct);
        if (digest is null)
        {
            return Denied<BoundActivityContext>();
        }

        var published = await catalog.ReadForRunAsync(connection, transaction, scope, digest, ct);
        if (!published.IsSuccess || published.Value.Manifest.Plan is not { } plan ||
            binding.WorkflowType != published.Value.Manifest.WorkflowType)
        {
            return Denied<BoundActivityContext>();
        }

        var node = DynamicExecution.Node(plan, scope.StepKey);
        if (!MatchesRoute(binding, node))
        {
            return Denied<BoundActivityContext>();
        }

        var bound = await RunActivityBindingStore.BindRunAsync(connection, transaction, binding, digest, ct);
        if (!bound.Success || !binding.Finalizer && !await IsEnabledAsync(connection, transaction, scope, ct))
        {
            return Denied<BoundActivityContext>();
        }

        var fence = Guid.NewGuid();
        if (!await RunActivityBindingStore.ClaimLeaseAsync(connection, transaction, binding, environment, fence, ct))
        {
            return Denied<BoundActivityContext>();
        }

        await transaction.CommitAsync(ct);
        var context = new BoundActivityContext(
            binding,
            fence,
            digest,
            bound.TraceParent,
            node?.TaskKind is { } taskKind && taskKind.IsPure(),
            node is { Type: "task" } or { FunctionVersionId: not null });
        _bound = context;
        return Result<BoundActivityContext>.Success(context);
    }

    private bool MatchesRoute(
        ActivityBinding binding,
        CompiledNode? node)
    {
        var kind = binding.Scope.StepKey == DynamicExecution.PlanStep ? "plan" : node?.Type;
        if (kind is null or "parallel" || binding.Finalizer != (kind == "end"))
        {
            return false;
        }

        var (activity, pool, queue) = DynamicExecution.Route(kind);
        if (pool != environment.Pool || binding.TaskQueue != ExecutionTopology.Queue(binding.Scope.Project, queue))
        {
            return false;
        }

        var activityId = DynamicExecution.ActivityId(binding.Scope.StepKey);
        if (kind == "approval" && binding.ActivityType == DynamicExecution.ApprovalResolveActivity)
        {
            // Distinct resolve activity IDs share an attempt fence only with retries of the same resolve.
            var prefix = activityId + ":resolve:";
            return binding.ActivityId.StartsWith(prefix, StringComparison.Ordinal) &&
                int.TryParse(binding.ActivityId.AsSpan(prefix.Length), out var sequence) && sequence is >= 1 and <= 32;
        }

        return binding.ActivityType == activity && binding.ActivityId == activityId;
    }

    public async Task<Result<Unit>> CheckAsync(
        ExecutionScope scope,
        CancellationToken ct)
    {
        if (!IsBoundTo(scope))
        {
            return Denied<Unit>();
        }

        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        return await CheckDbAsync(c, null, scope, ct) ? Result<Unit>.Success(default) : Denied<Unit>();
    }

    internal async Task<bool> CheckDbAsync(
        NpgsqlConnection c,
        NpgsqlTransaction? tx,
        ExecutionScope scope,
        CancellationToken ct,
        bool finalizer = false)
    {
        if (_bound is not { } bound || bound.Scope != scope || bound.Binding.Finalizer != finalizer)
        {
            return false;
        }

        // This check is also performed inside every write transaction holding the run lock.
        await using var cmd = Db.Command(c, tx, scope, """
            SELECT EXISTS(SELECT 1 FROM execution.activity_leases l JOIN execution.runs r USING(org,project,run_id)
              JOIN execution.worker_credentials w ON w.org=l.org AND w.project=l.project AND w.pool=l.pool
              JOIN execution.projects p ON p.org=l.org AND p.project=l.project
              WHERE l.org=@org AND l.project=@project AND l.run_id=@run AND l.activity_id=@activity
              AND l.fence=@fence AND l.attempt=@attempt AND l.invocation_id=@invocation AND l.worker_id=@worker
              AND l.expires_at>clock_timestamp() AND w.enabled AND w.token_hash=@token AND p.active
              AND r.deployment_id=@deployment AND r.manifest_digest=@digest AND r.temporal_run_id=l.workflow_run_id
              AND (@finish OR (r.status IN ('accepted','running') AND EXISTS(
                SELECT 1 FROM execution.deployment_access d JOIN execution.deployments m USING(org,project,deployment_id) WHERE m.digest=r.manifest_digest AND d.org=r.org AND d.project=r.project
                AND d.deployment_id=r.deployment_id AND d.enabled))))
            """,
            ("activity", bound.Binding.ActivityId),
            ("fence", bound.Fence),
            ("attempt", scope.AttemptNo),
            ("invocation", scope.InvocationId),
            ("worker", environment.WorkerId),
            ("token", ExecutionEnvironment.HashToken(environment.Token)),
            ("deployment", scope.DeploymentId),
            ("digest", bound.ManifestDigest),
            ("finish", finalizer));
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task ReleaseAsync(CancellationToken ct)
    {
        if (_bound is not { } bound)
        {
            return;
        }

        await using var c = await Db.OpenAsync(db, bound.Scope.Project, ct);
        await using var cmd = Db.Command(c, null, bound.Scope, """
            UPDATE execution.activity_leases SET expires_at=clock_timestamp()
            WHERE org=@org AND project=@project AND run_id=@run AND activity_id=@activity AND fence=@fence
            """,
            ("activity", bound.Binding.ActivityId),
            ("fence", bound.Fence));
        await cmd.ExecuteNonQueryAsync(ct);
    }
    internal async Task<bool> CredentialAsync(NpgsqlConnection c, NpgsqlTransaction? tx, ProjectScope scope, string pool, CancellationToken ct)
    {
        if (scope != environment.Scope || environment.Pool != pool)
            return false;
        await using var cmd = Db.Command(c, tx, scope, Guid.Empty, """
            SELECT EXISTS(SELECT 1 FROM execution.worker_credentials w JOIN execution.projects p USING(org,project)
            WHERE w.org=@org AND w.project=@project AND w.pool=@pool AND w.enabled AND p.active AND w.token_hash=@token)
            """, ("pool", pool), ("token", ExecutionEnvironment.HashToken(environment.Token)));
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }
    internal static async Task<bool> IsEnabledAsync(NpgsqlConnection c, NpgsqlTransaction? tx, ExecutionScope s, CancellationToken ct)
    {
        await using var cmd = Db.Command(c, tx, s, "SELECT EXISTS(SELECT 1 FROM execution.deployment_access d JOIN execution.deployments m USING(org,project,deployment_id) JOIN execution.runs r USING(org,project,deployment_id) WHERE d.org=@org AND d.project=@project AND d.deployment_id=@deployment AND r.run_id=@run AND d.enabled AND r.manifest_digest=m.digest)", ("deployment", s.DeploymentId));
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }
    private static Result<T> Denied<T>() =>
        RuntimeErrors.Fail<T>("activity_authority_denied", ErrorKind.Forbidden);
}
