using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure.Dynamic;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
namespace WionAgent.Runtime.Infrastructure;

/// <summary>Scoped AES-GCM JSON storage; all worker paths require the current activity lease.</summary>
public sealed class PostgresJsonArtifacts(NpgsqlDataSource db, ArtifactCrypto crypto, RunActivityAuthorizer authorizer) : IRunJsonArtifacts
{
    internal readonly record struct ArtifactRow(ArtifactReference Reference, string Kind, string Json);

    public async Task<Result<string>> ReadAsync(ExecutionScope scope, ArtifactReference reference, CancellationToken ct)
    {
        if (!DynamicExecution.IsScope(scope))
            return RuntimeErrors.Fail<string>("artifact_scope_denied", ErrorKind.Forbidden);
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        if (!await authorizer.CheckDbAsync(c, null, scope, ct))
            return RuntimeErrors.Fail<string>("artifact_scope_denied", ErrorKind.Forbidden);
        {
            var input = await DynamicStepRows.GetPreparedInputAsync(c, null, scope, ct);
            if (input is null || (reference != input &&
                !(authorizer.BoundActivityType == DynamicExecution.AgentActivity &&
                  (reference.ArtifactId == ExecutionIdentity.ModelInput(scope) ||
                   reference.ArtifactId == ExecutionIdentity.ModelOutput(scope) ||
                   reference.ArtifactId == ExecutionIdentity.ModelInput(scope, 1) ||
                   reference.ArtifactId == ExecutionIdentity.ModelOutput(scope, 1) ||
                   reference.ArtifactId == ExecutionIdentity.StepOutput(scope))) &&
                !(authorizer.BoundActivityType == DynamicExecution.TaskActivity &&
                  reference.ArtifactId == ExecutionIdentity.StepOutput(scope))))
                return RuntimeErrors.Fail<string>("artifact_scope_denied", ErrorKind.Forbidden);
        }
        var stored = await GetAsync(crypto, c, null, scope.Project, scope.RunId, reference.ArtifactId, ct);
        return stored is { } row && row.Reference == reference
            ? Result<string>.Success(row.Json) : RuntimeErrors.Fail<string>("artifact_not_found", ErrorKind.NotFound);
    }

    public async Task<Result<ArtifactReference>> SaveAsync(ExecutionScope scope, Guid artifactId, string json, CancellationToken ct)
    {
        var kind = authorizer.BoundActivityType switch
        {
            DynamicExecution.AgentActivity when artifactId == ExecutionIdentity.ModelInput(scope) || artifactId == ExecutionIdentity.ModelInput(scope, 1) => "model_input",
            DynamicExecution.AgentActivity when artifactId == ExecutionIdentity.ModelOutput(scope) || artifactId == ExecutionIdentity.ModelOutput(scope, 1) => "candidate",
            DynamicExecution.TaskActivity when artifactId == ExecutionIdentity.StepOutput(scope) => "tool_output",
            _ => null
        };
        if (!DynamicExecution.IsScope(scope) || kind is null)
            return RuntimeErrors.Fail<ArtifactReference>("artifact_scope_denied", ErrorKind.Forbidden);
        if (!JsonPayload.IsValid(json))
            return RuntimeErrors.Fail<ArtifactReference>("artifact_json_invalid");
        var reference = JsonPayload.Reference(artifactId, json);
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await PostgresRunStore.IsActiveAsync(c, tx, scope, true, ct) || !await authorizer.CheckDbAsync(c, tx, scope, ct))
            return RuntimeErrors.Fail<ArtifactReference>("artifact_scope_denied", ErrorKind.Forbidden);
        if (await DynamicStepRows.GetPreparedInputAsync(c, tx, scope, ct) is null)
            return RuntimeErrors.Fail<ArtifactReference>("step_not_prepared", ErrorKind.Forbidden);
        if (kind == "candidate")
        {
            var slot = artifactId == ExecutionIdentity.ModelOutput(scope, 1) ? 1 : 0;
            var receipt = await PostgresModelCallStore.ReadRowAsync(c, tx, scope, ExecutionIdentity.Call(scope, slot), ct);
            if (receipt?.Receipt.State != ModelCallState.Dispatching || receipt.DispatchAttempt != scope.AttemptNo)
                return RuntimeErrors.Fail<ArtifactReference>("candidate_dispatch_denied", ErrorKind.Forbidden);
        }
        var result = await PutAsync(crypto, c, tx, scope.Project, scope.RunId, reference, kind, json, ct);
        if (result.IsSuccess)
            await tx.CommitAsync(ct);
        return result;
    }

    internal static async Task<Result<ArtifactReference>> PutAsync(ArtifactCrypto crypto, NpgsqlConnection c, NpgsqlTransaction tx, ProjectScope project,
        Guid run, ArtifactReference reference, string kind, string json, CancellationToken ct)
    {
        if (!JsonPayload.Matches(reference, json))
            return RuntimeErrors.Fail<ArtifactReference>("artifact_json_invalid");
        await using (var cmd = Db.Command(c, tx, project, run, """
            INSERT INTO execution.artifacts(org,project,run_id,artifact_id,digest,size_bytes,kind,cipher,key_id,expires_at)
            VALUES(@org,@project,@run,@id,@digest,@size,@kind,@cipher,@key,CASE WHEN @kind IN ('model_input','candidate','agent_context') THEN clock_timestamp()+interval '30 days' ELSE NULL END) ON CONFLICT DO NOTHING
            """, ("id", reference.ArtifactId), ("digest", reference.Sha256), ("size", (int)reference.SizeBytes), ("kind", kind), ("cipher", crypto.Encrypt(project, run, reference, kind, json)), ("key", crypto.ActiveKeyId)))
            if (await cmd.ExecuteNonQueryAsync(ct) == 1)
                return Result<ArtifactReference>.Success(reference);

        var existing = await GetAsync(crypto, c, tx, project, run, reference.ArtifactId, ct);
        return existing is { } row && row.Reference == reference && row.Kind == kind && row.Json == json
            ? Result<ArtifactReference>.Success(reference) : RuntimeErrors.Fail<ArtifactReference>("artifact_id_conflict", ErrorKind.Conflict);
    }

    internal static async Task<ArtifactRow?> GetAsync(ArtifactCrypto crypto, NpgsqlConnection c, NpgsqlTransaction? tx, ProjectScope project,
        Guid run, Guid id, CancellationToken ct)
    {
        await using var cmd = Db.Command(c, tx, project, run, """
            SELECT digest,size_bytes,kind,key_id,cipher FROM execution.artifacts
            WHERE org=@org AND project=@project AND run_id=@run AND artifact_id=@id AND (expires_at IS NULL OR expires_at>clock_timestamp())
            """, ("id", id));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? DecodeRow(crypto, project, run, id, r) : null;
    }

    internal static async Task<Dictionary<Guid, ArtifactRow>> ReadBatchAsync(
        ArtifactCrypto crypto,
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ExecutionScope scope,
        Guid[] ids,
        CancellationToken ct)
    {
        await using var command = Db.Command(connection, transaction, scope, """
            SELECT digest,size_bytes,kind,key_id,cipher,artifact_id FROM execution.artifacts
            WHERE org=@org AND project=@project AND run_id=@run AND artifact_id=ANY(@ids)
                AND (expires_at IS NULL OR expires_at>clock_timestamp())
            """,
            ("ids", ids));
        await using var reader = await command.ExecuteReaderAsync(ct);
        var rows = new Dictionary<Guid, ArtifactRow>();
        while (await reader.ReadAsync(ct))
        {
            var id = reader.GetGuid(5);
            if (DecodeRow(crypto, scope.Project, scope.RunId, id, reader) is { } row)
            {
                rows.Add(id, row);
            }
        }

        return rows;
    }

    private static ArtifactRow? DecodeRow(
        ArtifactCrypto crypto,
        ProjectScope project,
        Guid run,
        Guid id,
        NpgsqlDataReader reader)
    {
        var reference = new ArtifactReference(id, reader.GetString(0), "application/json", reader.GetInt32(1));
        var kind = reader.GetString(2);
        var json = crypto.Decrypt(project, run, reference, kind, reader.GetString(3), reader.GetFieldValue<byte[]>(4));
        return json is null ? null : new(reference, kind, json);
    }
}
