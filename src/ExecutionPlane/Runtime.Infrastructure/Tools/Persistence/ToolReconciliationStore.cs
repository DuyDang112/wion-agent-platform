using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Operator-attested external evidence, not an automated remote truth verifier.
/// Records a resolution note; never changes the original tool receipt or run result.</summary>
public sealed class ToolReconciliationStore(NpgsqlDataSource db, ExecutionEnvironment env, RunActivityAuthorizer auth)
{
    public async Task<Result<Unit>> RecordAsync(Guid run, string node, string outcome, string evidenceId, CancellationToken ct)
    {
        if (run == Guid.Empty || node is not { Length: >= 1 and <= 64 } ||
            outcome is not ("confirmed_effect" or "no_effect") ||
            string.IsNullOrWhiteSpace(evidenceId) || evidenceId.Length > 160)
            return RuntimeErrors.Fail<Unit>("tool_reconciliation_invalid");
        var digest = PublishedCatalog.Digest(evidenceId);
        await using var c = await Db.OpenAsync(db, env.Scope, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await auth.CredentialAsync(c, tx, env.Scope, "operator", ct))
            return RuntimeErrors.Fail<Unit>("tool_reconciliation_denied", ErrorKind.Forbidden);
        await using (var query = Db.Command(c, tx, env.Scope, run, """
            SELECT status FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run FOR UPDATE
            """))
        {
            var status = (string?)await query.ExecuteScalarAsync(ct);
            if (status is null or "accepted" or "running" or "cancel_requested")
                return RuntimeErrors.Fail<Unit>("tool_reconciliation_run_active_or_missing", ErrorKind.Conflict);
        }
        await using (var command = Db.Command(c, tx, env.Scope, run, """
            INSERT INTO execution.tool_reconciliation(org,project,run_id,node_id,outcome,evidence_digest)
            SELECT t.org,t.project,t.run_id,t.node_id,@outcome,@digest FROM execution.tool_calls t
            WHERE t.org=@org AND t.project=@project AND t.run_id=@run AND t.node_id=@node
              AND t.state IN ('dispatching','unknown')
              AND NOT EXISTS(SELECT 1 FROM execution.activity_leases l WHERE l.org=t.org AND l.project=t.project
                AND l.run_id=t.run_id AND l.step_key=t.node_id AND l.expires_at>clock_timestamp())
            ON CONFLICT DO NOTHING
            """, ("node", node), ("outcome", outcome), ("digest", digest)))
            await command.ExecuteNonQueryAsync(ct);
        await using var exists = Db.Command(c, tx, env.Scope, run, """
            SELECT EXISTS(SELECT 1 FROM execution.tool_reconciliation
                WHERE org=@org AND project=@project AND run_id=@run AND node_id=@node
                    AND outcome=@outcome AND evidence_digest=@digest)
            """, ("node", node), ("outcome", outcome), ("digest", digest));
        if (!(bool)(await exists.ExecuteScalarAsync(ct))!)
            return RuntimeErrors.Fail<Unit>("tool_reconciliation_conflict_or_sender_active", ErrorKind.Conflict);
        await tx.CommitAsync(ct);
        return Result<Unit>.Success(default);
    }
}
