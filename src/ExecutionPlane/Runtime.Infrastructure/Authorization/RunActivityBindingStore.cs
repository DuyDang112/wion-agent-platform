using Npgsql;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Infrastructure;

internal static class RunActivityBindingStore
{
    internal static async Task<string?> ReadDigestAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ExecutionScope scope,
        CancellationToken ct)
    {
        await using var command = Db.Command(connection, transaction, scope, """
            SELECT manifest_digest FROM execution.runs
            WHERE org=@org AND project=@project AND run_id=@run AND deployment_id=@deployment
            """,
            ("deployment", scope.DeploymentId));
        return await command.ExecuteScalarAsync(ct) as string;
    }

    internal static async Task<(bool Success, string? TraceParent)> BindRunAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ActivityBinding binding,
        string digest,
        CancellationToken ct)
    {
        // The first activity may bind the engine run before the outbox acknowledges start.
        await using var command = Db.Command(connection, transaction, binding.Scope, """
            UPDATE execution.runs SET temporal_run_id=COALESCE(temporal_run_id,@engine),
              status=CASE WHEN status='accepted' THEN 'running' ELSE status END,
              revision=revision+CASE WHEN status='accepted' THEN 1 ELSE 0 END
            WHERE org=@org AND project=@project AND run_id=@run AND deployment_id=@deployment AND manifest_digest=@digest
              AND (temporal_run_id IS NULL OR temporal_run_id=@engine)
              AND (status IN ('accepted','running') OR @finish)
              AND EXISTS(SELECT 1 FROM execution.projects WHERE org=@org AND project=@project AND active)
            RETURNING trace_parent
            """,
            ("engine", binding.WorkflowRunId),
            ("deployment", binding.Scope.DeploymentId),
            ("digest", digest),
            ("finish", binding.Finalizer));
        await using var row = await command.ExecuteReaderAsync(ct);
        return await row.ReadAsync(ct)
            ? (true, row.IsDBNull(0) ? null : row.GetString(0))
            : (false, null);
    }

    internal static async Task<bool> ClaimLeaseAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ActivityBinding binding,
        ExecutionEnvironment environment,
        Guid fence,
        CancellationToken ct)
    {
        var scope = binding.Scope;
        await using var command = Db.Command(connection, transaction, scope, """
            INSERT INTO execution.activity_leases(org,project,run_id,activity_id,invocation_id,step_key,attempt,workflow_run_id,pool,worker_id,fence,expires_at)
            VALUES(@org,@project,@run,@activity,@invocation,@step,@attempt,@engine,@pool,@worker,@fence,clock_timestamp()+interval '60 seconds')
            ON CONFLICT(org,project,run_id,activity_id) DO UPDATE SET attempt=EXCLUDED.attempt,
                worker_id=EXCLUDED.worker_id,fence=EXCLUDED.fence,expires_at=EXCLUDED.expires_at
            WHERE activity_leases.attempt<EXCLUDED.attempt AND activity_leases.invocation_id=EXCLUDED.invocation_id
              AND activity_leases.workflow_run_id=EXCLUDED.workflow_run_id AND activity_leases.pool=EXCLUDED.pool
            """,
            ("activity", binding.ActivityId),
            ("invocation", scope.InvocationId),
            ("step", scope.StepKey),
            ("attempt", scope.AttemptNo),
            ("engine", binding.WorkflowRunId),
            ("pool", environment.Pool),
            ("worker", environment.WorkerId),
            ("fence", fence));
        return await command.ExecuteNonQueryAsync(ct) == 1;
    }
}
