using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Admission pins an immutable previous accepted output. Finalization advances it by CAS.
/// An older concurrent run cannot overwrite a newer revision; revocation prevents recall/write.</summary>
internal static class ConversationMemory
{
    internal static async Task<bool> BindAsync(NpgsqlConnection c, NpgsqlTransaction tx,
        ProjectScope scope, Guid run, Guid deployment, Guid id, CancellationToken ct)
    {
        // Lock order is always run then conversation (including finalizer).
        await using var command = Db.Command(c, tx, scope, run, """
            INSERT INTO execution.run_conversations(org,project,run_id,conversation_id,pinned_revision,prior_run_id,prior_ref)
            SELECT org,project,@run,conversation_id,revision,latest_run_id,latest_ref
            FROM execution.agent_conversations
            WHERE org=@org AND project=@project AND conversation_id=@id AND deployment_id=@deployment
                AND consent AND expires_at>clock_timestamp()
            ON CONFLICT DO NOTHING
            """, ("id", id), ("deployment", deployment));
        await command.ExecuteNonQueryAsync(ct);
        await using var check = Db.Command(c, tx, scope, run, """
            SELECT EXISTS(SELECT 1 FROM execution.run_conversations b JOIN execution.agent_conversations c
                USING(org,project,conversation_id)
                WHERE b.org=@org AND b.project=@project AND b.run_id=@run AND b.conversation_id=@id
                AND c.deployment_id=@deployment AND c.consent AND c.expires_at>clock_timestamp())
            """, ("id", id), ("deployment", deployment));
        return (bool)(await check.ExecuteScalarAsync(ct))!;
    }

    internal static async Task<Result<AgentEvidence?>> ReadAsync(ArtifactCrypto crypto, NpgsqlConnection c,
        NpgsqlTransaction tx, ExecutionScope scope, CancellationToken ct)
    {
        Guid prior; ArtifactReference? reference; long revision;
        await using (var command = Db.Command(c, tx, scope, """
            SELECT b.prior_run_id,b.prior_ref,b.pinned_revision FROM execution.run_conversations b
            JOIN execution.agent_conversations c USING(org,project,conversation_id)
            WHERE b.org=@org AND b.project=@project AND b.run_id=@run AND c.deployment_id=@deployment
                AND c.consent AND c.expires_at>clock_timestamp() AND b.state='pinned'
            """, ("deployment", scope.DeploymentId)))
        await using (var row = await command.ExecuteReaderAsync(ct))
        {
            if (!await row.ReadAsync(ct)) return Denied();
            if (row.IsDBNull(0)) return Result<AgentEvidence?>.Success(null);
            prior = row.GetGuid(0); reference = JsonSerializer.Deserialize<ArtifactReference>(row.GetString(1));
            revision = row.GetInt64(2);
        }
        if (reference is null) return Denied();
        // The pointer was created exclusively in the accepted terminal transaction.
        var artifact = await PostgresJsonArtifacts.GetAsync(crypto, c, tx, scope.Project, prior, reference.ArtifactId, ct);
        if (artifact is not { Kind: "candidate" } || artifact.Value.Reference != reference) return Denied();
        return Result<AgentEvidence?>.Success(new($"conversation:{revision}", "conversation-memory", reference, artifact.Value.Json));
    }

    internal static async Task AdvanceAsync(NpgsqlConnection c, NpgsqlTransaction tx,
        ExecutionScope scope, ArtifactReference output, CancellationToken ct)
    {
        // No memory write on failure, cancellation or stale consent. Do not turn a
        // losing CAS into another model call or replace the accepted workflow output.
        await using var command = Db.Command(c, tx, scope, """
            WITH advanced AS (
                UPDATE execution.agent_conversations c
                SET latest_run_id=@run,latest_ref=@ref,revision=c.revision+1
                FROM execution.run_conversations b
                WHERE b.org=@org AND b.project=@project AND b.run_id=@run AND b.state='pinned'
                  AND c.org=b.org AND c.project=b.project AND c.conversation_id=b.conversation_id
                  AND c.deployment_id=@deployment AND c.consent AND c.expires_at>clock_timestamp()
                  AND c.revision=b.pinned_revision
                RETURNING c.conversation_id
            )
            UPDATE execution.run_conversations SET state=CASE WHEN EXISTS(SELECT 1 FROM advanced)
                THEN 'saved' ELSE 'skipped' END
            WHERE org=@org AND project=@project AND run_id=@run AND state='pinned'
            """, ("ref", JsonSerializer.Serialize(output)), ("deployment", scope.DeploymentId));
        await command.ExecuteNonQueryAsync(ct);
    }

    private static Result<AgentEvidence?> Denied() =>
        RuntimeErrors.Fail<AgentEvidence?>("conversation_memory_denied", ErrorKind.Forbidden);
}
