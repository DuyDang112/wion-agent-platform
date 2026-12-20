using WionAgent.Runtime.Abstractions.Dynamic;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Activity-scoped binding and DB-fenced lease. Attempts supersede older workers; no automatic lease stealing.</summary>
public sealed class RunActivityAuthorizer(NpgsqlDataSource db, ExecutionEnvironment environment, PublishedCatalog? catalog = null) : IRunActivityAuthorizer, IRunTraceContext
{
    public string? TraceParent { get; private set; }
    private ActivityBinding? _binding;
    private Guid _fence;
    internal string? BoundActivityType => _binding?.ActivityType;
    public async Task<Result<Unit>> BindAsync(ActivityBinding binding, CancellationToken ct)
    {
        if (_binding is not null) return Denied();
        var s = binding.Scope;
        if (s.Project != environment.Scope || !DynamicExecution.IsScope(s) ||
            binding.WorkflowId != DefaultExecutionProfile.WorkflowId(s.Project, s.RunId) ||
            string.IsNullOrWhiteSpace(binding.WorkflowRunId)) return Denied();

        await using var c = await Db.OpenAsync(db, s.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await CredentialAsync(c, tx, s.Project, environment.Pool, ct)) return Denied();

        string activity, pool, queue, activityId;

        if (catalog is null) return Denied();
        var published = await catalog.ReadAsync(c, tx, s.Project, s.DeploymentId, ct);
        if (!published.IsSuccess || published.Value.Manifest.Plan is not { } plan) return Denied();
        var node = DynamicExecution.Node(plan, s.StepKey);
        var kind = s.StepKey == DynamicExecution.PlanStep ? "plan" : node?.Type;
        if (kind is null || binding.Finalizer != (kind == "end")) return Denied();
        (activity, pool, queue) = DynamicExecution.Route(kind);
        activityId = DynamicExecution.ActivityId(s.StepKey);
        if (kind == "approval" && binding.ActivityType == DynamicExecution.ApprovalResolveActivity)
        {
            activity = DynamicExecution.ApprovalResolveActivity;
            // Unique deterministic IDs for distinct resolve activities; retries of the same ID still fence.
            var prefix = activityId + ":resolve:";
            if (!binding.ActivityId.StartsWith(prefix, StringComparison.Ordinal) ||
                !int.TryParse(binding.ActivityId.AsSpan(prefix.Length), out var sequence) || sequence is < 1 or > 32)
                return Denied();
            activityId = binding.ActivityId;
        }

        if (pool != environment.Pool || binding.ActivityType != activity ||
            binding.ActivityId != activityId || binding.TaskQueue != DefaultExecutionProfile.Queue(s.Project, queue))
            return Denied();
        // Bind the actual engine run ID even if its start acknowledgement has not yet reached the outbox.
        await using (var cmd = Db.Command(c, tx, s, """
            UPDATE execution.runs SET temporal_run_id=COALESCE(temporal_run_id,@engine),
              status=CASE WHEN status='accepted' THEN 'running' ELSE status END,
              revision=revision+CASE WHEN status='accepted' THEN 1 ELSE 0 END
            WHERE org=@org AND project=@project AND run_id=@run AND deployment_id=@deployment
              AND (temporal_run_id IS NULL OR temporal_run_id=@engine)
              AND (status IN ('accepted','running') OR @finish)
              AND EXISTS(SELECT 1 FROM execution.projects WHERE org=@org AND project=@project AND active)
            """, ("engine", binding.WorkflowRunId), ("deployment", s.DeploymentId), ("finish", binding.Finalizer)))
            if (await cmd.ExecuteNonQueryAsync(ct) != 1) return Denied();
        if (!binding.Finalizer && !await IsEnabledAsync(c, tx, s, ct)) return Denied();
        var fence = Guid.NewGuid();
        await using (var cmd = Db.Command(c, tx, s, """
            INSERT INTO execution.activity_leases(org,project,run_id,activity_id,invocation_id,step_key,attempt,workflow_run_id,pool,worker_id,fence,expires_at)
            VALUES(@org,@project,@run,@activity,@invocation,@step,@attempt,@engine,@pool,@worker,@fence,clock_timestamp()+interval '60 seconds')
            ON CONFLICT(org,project,run_id,activity_id) DO UPDATE SET attempt=EXCLUDED.attempt,
                worker_id=EXCLUDED.worker_id,fence=EXCLUDED.fence,expires_at=EXCLUDED.expires_at
            WHERE activity_leases.attempt<EXCLUDED.attempt AND activity_leases.invocation_id=EXCLUDED.invocation_id
              AND activity_leases.workflow_run_id=EXCLUDED.workflow_run_id AND activity_leases.pool=EXCLUDED.pool
            """, ("activity", binding.ActivityId), ("invocation", s.InvocationId), ("step", s.StepKey), ("attempt", s.AttemptNo),
            ("engine", binding.WorkflowRunId), ("pool", pool), ("worker", environment.WorkerId), ("fence", fence)))
            if (await cmd.ExecuteNonQueryAsync(ct) != 1) return Denied();
        await using (var trace = Db.Command(c, tx, s, "SELECT trace_parent FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run"))
            TraceParent = await trace.ExecuteScalarAsync(ct) as string;
        await tx.CommitAsync(ct);
        _binding = binding; _fence = fence;
        return Result<Unit>.Success(default);
    }

    public async Task<Result<Unit>> CheckAsync(ExecutionScope scope, CancellationToken ct)
    {
        if (_binding?.Scope != scope) return Denied();
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        return await CheckDbAsync(c, null, scope, ct) ? Result<Unit>.Success(default) : Denied();
    }

    internal async Task<bool> CheckDbAsync(NpgsqlConnection c, NpgsqlTransaction? tx, ExecutionScope s, CancellationToken ct, bool finalizer = false)
    {
        if (_binding is not { } b || b.Scope != s || b.Finalizer != finalizer) return false;
        // This check is also performed inside every write transaction holding the run lock.
        await using var cmd = Db.Command(c, tx, s, """
            SELECT EXISTS(SELECT 1 FROM execution.activity_leases l JOIN execution.runs r USING(org,project,run_id)
              JOIN execution.worker_credentials w ON w.org=l.org AND w.project=l.project AND w.pool=l.pool
              JOIN execution.projects p ON p.org=l.org AND p.project=l.project
              WHERE l.org=@org AND l.project=@project AND l.run_id=@run AND l.activity_id=@activity
              AND l.fence=@fence AND l.attempt=@attempt AND l.invocation_id=@invocation AND l.worker_id=@worker
              AND l.expires_at>clock_timestamp() AND w.enabled AND w.token_hash=@token AND p.active
              AND r.deployment_id=@deployment AND r.temporal_run_id=l.workflow_run_id
              AND (@finish OR (r.status IN ('accepted','running') AND EXISTS(
                SELECT 1 FROM execution.deployment_access d JOIN execution.deployments m USING(org,project,deployment_id) WHERE m.digest=r.manifest_digest AND d.org=r.org AND d.project=r.project
                AND d.deployment_id=r.deployment_id AND d.enabled))))
            """, ("activity", b.ActivityId), ("fence", _fence), ("attempt", s.AttemptNo), ("invocation", s.InvocationId),
            ("worker", environment.WorkerId), ("token", ExecutionEnvironment.HashToken(environment.Token)), ("deployment", s.DeploymentId), ("finish", finalizer));
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task ReleaseAsync(CancellationToken ct)
    {
        if (_binding is not { } b) return;
        await using var c = await Db.OpenAsync(db, b.Scope.Project, ct);
        await using var cmd = Db.Command(c, null, b.Scope, """
            UPDATE execution.activity_leases SET expires_at=clock_timestamp()
            WHERE org=@org AND project=@project AND run_id=@run AND activity_id=@activity AND fence=@fence
            """, ("activity", b.ActivityId), ("fence", _fence));
        await cmd.ExecuteNonQueryAsync(ct);
    }
    internal async Task<bool> CredentialAsync(NpgsqlConnection c, NpgsqlTransaction? tx, ProjectScope scope, string pool, CancellationToken ct)
    {
        if (scope != environment.Scope || environment.Pool != pool) return false;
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
    private static Result<Unit> Denied() => RuntimeErrors.Fail<Unit>("activity_authority_denied", ErrorKind.Forbidden);
}
