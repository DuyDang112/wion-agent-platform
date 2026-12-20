using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Trusted operator-only explicit consent. Never accept conversation identifiers from agent input.</summary>
public sealed class ConversationStore(NpgsqlDataSource db, ExecutionEnvironment env,
    RunActivityAuthorizer auth, PublishedCatalog catalog)
{
    public async Task<Result<Unit>> OpenAsync(Guid id, Guid deployment, CancellationToken ct)
    {
        if (id == Guid.Empty || deployment == Guid.Empty) return Denied();
        await using var c = await Db.OpenAsync(db, env.Scope, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await auth.CredentialAsync(c, tx, env.Scope, "operator", ct)) return Denied();
        var published = await catalog.ReadAsync(c, tx, env.Scope, deployment, ct);
        if (!published.IsSuccess || published.Value.Manifest.Plan?.Nodes.Count(n => n.ConversationMemory) != 1)
            return Denied();

        await using var cmd = Db.Command(c, tx, env.Scope, Guid.Empty, """
            INSERT INTO execution.agent_conversations(org,project,conversation_id,deployment_id,expires_at)
            VALUES(@org,@project,@id,@deployment,clock_timestamp()+interval '7 days')
            ON CONFLICT DO NOTHING
            """, ("id", id), ("deployment", deployment));
        await cmd.ExecuteNonQueryAsync(ct);
        await using var check = Db.Command(c, tx, env.Scope, Guid.Empty, """
            SELECT EXISTS(SELECT 1 FROM execution.agent_conversations
                WHERE org=@org AND project=@project AND conversation_id=@id AND deployment_id=@deployment
                AND consent AND expires_at>clock_timestamp())
            """, ("id", id), ("deployment", deployment));
        if (!(bool)(await check.ExecuteScalarAsync(ct))!) return Denied();
        await tx.CommitAsync(ct);
        return Result<Unit>.Success(default);
    }

    public async Task<Result<Unit>> RevokeAsync(Guid id, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, env.Scope, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await auth.CredentialAsync(c, tx, env.Scope, "operator", ct)) return Denied();
        await using var command = Db.Command(c, tx, env.Scope, Guid.Empty, """
            UPDATE execution.agent_conversations SET consent=false, latest_run_id=NULL, latest_ref=NULL,
                revision=revision+CASE WHEN consent THEN 1 ELSE 0 END
            WHERE org=@org AND project=@project AND conversation_id=@id
            """, ("id", id));
        if (await command.ExecuteNonQueryAsync(ct) != 1) return Denied();
        await tx.CommitAsync(ct);
        return Result<Unit>.Success(default);
    }

    private static Result<Unit> Denied() => RuntimeErrors.Fail<Unit>("conversation_denied", ErrorKind.Forbidden);
}
