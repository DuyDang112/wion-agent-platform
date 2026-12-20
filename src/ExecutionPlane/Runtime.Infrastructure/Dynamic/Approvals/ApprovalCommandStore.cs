using WionAgent.Runtime.Abstractions.Execution;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

public sealed record ApprovalProjection(string NodeId, DateTimeOffset Deadline, string? Decision, Guid? CommandId, string State);

/// <summary>Operator-only durable decision. First valid decision wins; retries of identical commands are harmless.
/// Run row lock orders decision, expiry and cancellation.</summary>
public sealed class ApprovalCommandStore(NpgsqlDataSource db, ExecutionEnvironment env, RunActivityAuthorizer auth)
{
    public async Task<Result<Unit>> DecideAsync(Guid run, string node, Guid commandId, string decision, CancellationToken ct, bool useUpdate = false)
    {
        if (run == Guid.Empty || commandId == Guid.Empty || node is not { Length: >= 1 and <= 64 } ||
            decision is not ("approve" or "reject"))
            return RuntimeErrors.Fail<Unit>("approval_command_invalid");
        await using var c = await Db.OpenAsync(db, env.Scope, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await auth.CredentialAsync(c, tx, env.Scope, "operator", ct))
            return RuntimeErrors.Fail<Unit>("approval_authority_denied", ErrorKind.Forbidden);

        bool active;
        await using (var cmd = Db.Command(c, tx, env.Scope, run, """
            SELECT r.status IN ('accepted','running') AND r.dynamic_next=@node AND EXISTS (
                SELECT 1 FROM execution.deployment_access d JOIN execution.deployments m USING(org,project,deployment_id)
                WHERE d.org=r.org AND d.project=r.project AND d.deployment_id=r.deployment_id
                  AND d.enabled AND m.digest=r.manifest_digest)
            FROM execution.runs r WHERE r.org=@org AND r.project=@project AND r.run_id=@run FOR UPDATE OF r
            """, ("node", node)))
            active = (await cmd.ExecuteScalarAsync(ct)) is true;

        // Resolve duplicates even when the run already advanced. Reject command IDs reused for other nodes.
        await using (var cmd = Db.Command(c, tx, env.Scope, run, """
            SELECT node_id,decision FROM execution.approval_requests
            WHERE org=@org AND project=@project AND run_id=@run AND command_id=@command
            """, ("command",commandId)))
        await using (var row = await cmd.ExecuteReaderAsync(ct))
            if (await row.ReadAsync(ct))
                return row.GetString(0) == node && row.GetString(1) == decision
                    ? Result<Unit>.Success(default) : Conflict();

        if (!active) return Conflict();
        await using (var command = Db.Command(c, tx, env.Scope, run, """
            SELECT EXISTS(SELECT 1 FROM execution.outbox WHERE org=@org AND project=@project AND run_id=@run AND command_id=@command)
            """, ("command", commandId)))
            if ((bool)(await command.ExecuteScalarAsync(ct))!) return Conflict();
        await using (var cmd = Db.Command(c, tx, env.Scope, run, """
            UPDATE execution.approval_requests SET decision=@decision,command_id=@command,decided_at=clock_timestamp()
            WHERE org=@org AND project=@project AND run_id=@run AND node_id=@node
                AND decision IS NULL AND deadline>clock_timestamp()
            """, ("decision",decision), ("command",commandId), ("node",node)))
            if (await cmd.ExecuteNonQueryAsync(ct) != 1) return Conflict();

        await using (var outbox = Db.Command(c, tx, env.Scope, run, """
            INSERT INTO execution.outbox(org,project,run_id,command_id,kind,sequence_no)
            SELECT @org,@project,@run,@command,@kind,COALESCE(MAX(sequence_no),0)+1
            FROM execution.outbox WHERE org=@org AND project=@project AND run_id=@run
            """, ("command", commandId), ("kind", useUpdate ? "approval_update" : "approval_signal")))
            await outbox.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return Result<Unit>.Success(default);
    }

    public async Task<IReadOnlyList<ApprovalProjection>> ReadAsync(Guid run, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, env.Scope, ct);
        if (!await auth.CredentialAsync(c, null, env.Scope, "operator", ct)) throw new UnauthorizedAccessException();
        var result = new List<ApprovalProjection>();
        await using var cmd = Db.Command(c, null, env.Scope, run, """
            SELECT a.node_id,a.deadline,a.decision,a.command_id,
                CASE WHEN a.decision IS NOT NULL THEN 'decided'
                     WHEN r.status IN ('cancel_requested','canceled') THEN 'canceled'
                     WHEN r.status NOT IN ('accepted','running') THEN 'abandoned'
                     WHEN a.deadline<=clock_timestamp() THEN 'expiring'
                     ELSE 'pending' END
            FROM execution.approval_requests a JOIN execution.runs r USING(org,project,run_id)
            WHERE a.org=@org AND a.project=@project AND a.run_id=@run ORDER BY a.node_id
            """);
        await using var rows = await cmd.ExecuteReaderAsync(ct);
        while (await rows.ReadAsync(ct))
            result.Add(new(rows.GetString(0), rows.GetFieldValue<DateTimeOffset>(1),
                rows.IsDBNull(2) ? null : rows.GetString(2), rows.IsDBNull(3) ? null : rows.GetGuid(3), rows.GetString(4)));
        return result;
    }

    private static Result<Unit> Conflict() => RuntimeErrors.Fail<Unit>("approval_conflict_or_not_pending", ErrorKind.Conflict);
}
