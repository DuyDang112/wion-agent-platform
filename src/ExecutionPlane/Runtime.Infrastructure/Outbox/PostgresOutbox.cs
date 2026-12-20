using System.Text.Json;
using Npgsql;
using WionAgent.Runtime.Abstractions.Operations;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
namespace WionAgent.Runtime.Infrastructure;

public sealed record OutboxLease(Guid RunId, Guid CommandId, string Kind, Guid Fence, int Attempt, bool DeliveryExpired);
public sealed record ProjectionCandidate(Guid RunId, string EngineRunId, Guid Fence);

/// <summary>Durable ordered start/cancel delivery. Lease only covers the RPC dispatch; no SQL transaction across network.</summary>
public sealed partial class PostgresOutbox(NpgsqlDataSource db, ExecutionEnvironment env, RunActivityAuthorizer auth)
{
    public async Task<OutboxLease?> ClaimAsync(CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, env.Scope, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await auth.CredentialAsync(c, tx, env.Scope, "dispatch", ct)) throw new UnauthorizedAccessException();
        var fence = Guid.NewGuid();
        OutboxLease? lease = null;
        await using (var cmd = Db.Command(c, tx, env.Scope, Guid.Empty, """
            WITH candidate AS(
              SELECT a.org,a.project,a.run_id,a.command_id FROM execution.outbox a
              WHERE a.org=@org AND a.project=@project AND a.state='pending' AND a.next_attempt<=clock_timestamp()
               AND (a.lease_until IS NULL OR a.lease_until<=clock_timestamp())
               AND NOT EXISTS(SELECT 1 FROM execution.outbox b WHERE b.org=a.org AND b.project=a.project AND b.run_id=a.run_id
                  AND b.sequence_no<a.sequence_no AND b.state<>'sent')
              ORDER BY a.created_at LIMIT 1 FOR UPDATE OF a SKIP LOCKED
            )
            UPDATE execution.outbox a SET lease=@fence,lease_until=clock_timestamp()+interval '30 seconds',attempts=attempts+1
             FROM candidate c WHERE a.org=c.org AND a.project=c.project AND a.run_id=c.run_id AND a.command_id=c.command_id
             RETURNING a.run_id,a.command_id,a.kind,a.attempts,a.created_at<clock_timestamp()-interval '24 hours'
            """, ("fence", fence)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            if (await r.ReadAsync(ct)) lease = new(r.GetGuid(0), r.GetGuid(1), r.GetString(2), fence, r.GetInt32(3), r.GetBoolean(4));
        await tx.CommitAsync(ct); return lease;
    }
    public async Task AckAsync(OutboxLease lease, string? engineRunId, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, env.Scope, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await auth.CredentialAsync(c, tx, env.Scope, "dispatch", ct)) throw new UnauthorizedAccessException();
        await using (var cmd = Db.Command(c, tx, env.Scope, lease.RunId, "SELECT 1 FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run FOR UPDATE"))
            if (await cmd.ExecuteScalarAsync(ct) is null) throw new InvalidOperationException("Missing outbox run.");
        await using (var cmd = Db.Command(c, tx, env.Scope, lease.RunId, """
            UPDATE execution.outbox SET state='sent',lease=NULL,lease_until=NULL,last_error=NULL
            WHERE org=@org AND project=@project AND run_id=@run AND command_id=@command AND lease=@fence AND state='pending'
            """, ("command", lease.CommandId), ("fence", lease.Fence)))
            if (await cmd.ExecuteNonQueryAsync(ct) != 1) return;
        if (lease.Kind == "start")
        {
            if (string.IsNullOrWhiteSpace(engineRunId)) throw new InvalidOperationException("Engine handle required.");
            await using var cmd = Db.Command(c, tx, env.Scope, lease.RunId, """
                UPDATE execution.runs SET temporal_run_id=COALESCE(temporal_run_id,@engine),
                status=CASE WHEN status='accepted' THEN 'running' ELSE status END,revision=revision+1
                WHERE org=@org AND project=@project AND run_id=@run AND (temporal_run_id IS NULL OR temporal_run_id=@engine)
                """, ("engine", engineRunId));
            if (await cmd.ExecuteNonQueryAsync(ct) != 1) throw new InvalidOperationException("Engine identity conflict.");
        }
        await tx.CommitAsync(ct);
        ExecutionTelemetry.Record("dispatch_ack");
    }
    public async Task RetryAsync(OutboxLease lease, string error, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, env.Scope, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await auth.CredentialAsync(c, tx, env.Scope, "dispatch", ct)) throw new UnauthorizedAccessException();
        await using (var cmd = Db.Command(c, tx, env.Scope, lease.RunId, "SELECT 1 FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run FOR UPDATE"))
            await cmd.ExecuteScalarAsync(ct);
        string? state;
        await using (var cmd = Db.Command(c, tx, env.Scope, lease.RunId, """
            UPDATE execution.outbox SET state=CASE WHEN created_at<clock_timestamp()-interval '24 hours' THEN 'dead' ELSE 'pending' END,
              lease=NULL,lease_until=NULL,next_attempt=clock_timestamp()+make_interval(secs=>@delay),last_error=@error
            WHERE org=@org AND project=@project AND run_id=@run AND command_id=@command AND lease=@fence AND state='pending'
            RETURNING state
            """, ("delay", Math.Min(60, 1 << Math.Min(lease.Attempt, 6))), ("error", error), ("command", lease.CommandId), ("fence", lease.Fence)))
            state = (string?)await cmd.ExecuteScalarAsync(ct);
        if (state == "dead")
        {
            var result = new WorkflowExecutionResult(lease.RunId, "needs_reconciliation", null, "outbox_delivery_unresolved");
            await using var cmd = Db.Command(c, tx, env.Scope, lease.RunId, """
                UPDATE execution.runs SET status='needs_reconciliation',dynamic_next=NULL,result_json=@result,finished_at=clock_timestamp(),revision=revision+1
                WHERE org=@org AND project=@project AND run_id=@run AND status IN ('accepted','running','cancel_requested')
                """, ("result", JsonSerializer.Serialize(result)));
            if (await cmd.ExecuteNonQueryAsync(ct) == 1)
                await ProjectInterruptedStepsAsync(c, tx, lease.RunId, result.Status, result.ErrorCode!, ct);
        }
        await tx.CommitAsync(ct);
        if (state is not null) ExecutionTelemetry.Record(state == "dead" ? "dispatch_dead" : "dispatch_retry");
    }

}
