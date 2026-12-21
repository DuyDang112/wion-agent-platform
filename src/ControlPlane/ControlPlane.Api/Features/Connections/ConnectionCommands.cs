using System.Text;
using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Workflow.Compiler;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Api;

internal sealed class ConnectionCommands(ControlDatabase db, ProviderCredentialVault vault)
{
    public async Task<IResult> PublishConnectionAsync(HttpConnectionDefinition request, string actor, CancellationToken ct)
    {
        try { _ = HttpConnectionRules.Validate(request); }
        catch (DefinitionException error) { return ApiResults.DefinitionRejected(error); }
        if (!HttpTaskTrust.Allows(request)) return ApiResults.Error("http_origin_denied", 403);

        var configuration = request with { Operations = [] };
        var raw = DefinitionContent.Encode(configuration);
        if (Encoding.UTF8.GetByteCount(raw) > 16_384) return ApiResults.Invalid();
        var id = ExecutionIdentity.Derive(db.Scope.ProjectId, "http-connection:" + request.Name);
        var version = DefinitionContent.Id(raw);
        var digest = DefinitionContent.Digest(raw);

        await using var connection = await db.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (!await DirectorySql.LockAdminAsync(connection, transaction, db.Scope.OrganizationId, db.Scope.ProjectId, actor, ct))
            return ApiResults.Error("admin_required", 403);
        await DeclarativeTaskStore.LockProjectAsync(connection, transaction, db.Scope, true, ct);
        await using (var root = db.Command(connection, transaction, """
            INSERT INTO execution.http_connections(org,project,id,name) VALUES(@org,@project,@id,@name)
            ON CONFLICT DO NOTHING
            """, ("id", id), ("name", request.Name)))
            await root.ExecuteNonQueryAsync(ct);
        long revision;
        await using (var lookup = db.Command(connection, transaction, """
            SELECT revision FROM execution.http_connections WHERE org=@org AND project=@project AND id=@id AND name=@name
            """, ("id", id), ("name", request.Name)))
        {
            if (await lookup.ExecuteScalarAsync(ct) is not long value) return ApiResults.Conflict();
            revision = value;
        }
        await using (var insert = db.Command(connection, transaction, """
            INSERT INTO execution.http_connection_versions(org,project,version_id,connection_id,version,digest,canonical_json)
            VALUES(@org,@project,@version_id,@id,@version,@digest,@raw) ON CONFLICT DO NOTHING
            """, ("version_id", version), ("id", id), ("version", request.Version), ("digest", digest), ("raw", raw)))
        {
            bool inserted = await insert.ExecuteNonQueryAsync(ct) == 1;
            if (!inserted && await ReadVersionAsync(connection, transaction, id, version, ct) is null)
                return ApiResults.Conflict();
            if (inserted)
                await db.AuditAsync(connection, transaction, actor, "http.connection.published", version, revision, ct);
        }
        foreach (var operation in request.Operations.OrderBy(o => o.Name, StringComparer.Ordinal).ThenBy(o => o.Version))
            if (await InsertOperationAsync(connection, transaction, actor, version, configuration, operation, ct) is null)
                return ApiResults.Conflict();
        await transaction.CommitAsync(ct);
        return Results.Ok(new HttpConnectionPublication(id, version, digest, revision));
    }

    public async Task<IResult> PublishOperationAsync(Guid id, PublishHttpOperation request, string actor, CancellationToken ct)
    {
        try { HttpConnectionRules.ValidateOperation(request.Operation); }
        catch (DefinitionException error) { return ApiResults.DefinitionRejected(error); }
        if (id == Guid.Empty || request.ConnectionVersionId == Guid.Empty) return ApiResults.Invalid();

        await using var connection = await db.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (!await DirectorySql.LockAdminAsync(connection, transaction, db.Scope.OrganizationId, db.Scope.ProjectId, actor, ct))
            return ApiResults.Error("admin_required", 403);
        await DeclarativeTaskStore.LockProjectAsync(connection, transaction, db.Scope, true, ct);
        var configuration = await ReadVersionAsync(connection, transaction, id, request.ConnectionVersionId, ct);
        if (configuration is null) return Results.NotFound();
        if (!HttpTaskTrust.Allows(configuration)) return ApiResults.Error("http_origin_denied", 403);
        var result = await InsertOperationAsync(connection, transaction, actor, request.ConnectionVersionId, configuration, request.Operation, ct);
        if (result is null) return ApiResults.Conflict();
        await transaction.CommitAsync(ct);
        return Results.Ok(result);
    }

    public async Task<IResult> ChangeStateAsync(Guid id, SetHttpConnectionState request, string actor, CancellationToken ct)
    {
        if (id == Guid.Empty || !ValidRevision(request.ExpectedRevision)) return ApiResults.Invalid();
        await using var connection = await db.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (!await DirectorySql.LockAdminAsync(connection, transaction, db.Scope.OrganizationId, db.Scope.ProjectId, actor, ct))
            return ApiResults.Error("admin_required", 403);
        await DeclarativeTaskStore.LockProjectAsync(connection, transaction, db.Scope, true, ct);
        await using var update = db.Command(connection, transaction, """
            UPDATE execution.http_connections SET enabled=@enabled,revision=revision+1
            WHERE org=@org AND project=@project AND id=@id AND revision=@expected RETURNING revision
            """, ("id", id), ("enabled", request.Enabled), ("expected", request.ExpectedRevision));
        if (await update.ExecuteScalarAsync(ct) is not long revision) return ApiResults.Conflict();
        await db.AuditAsync(connection, transaction, actor, "http.connection.state", id, revision, ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { revision });
    }

    public async Task<IResult> RotateCredentialAsync(Guid id, RotateHttpCredential request, string actor, CancellationToken ct)
    {
        if (id == Guid.Empty || request.ConnectionVersionId == Guid.Empty || !ValidRevision(request.ExpectedRevision) ||
            request.Secret is { } secret && (secret.Length is < 1 or > 4096 || secret.Any(c => c is <= ' ' or > '~')) ||
            request.ClientId is { } client && (client.Length is < 1 or > 256 || client.Any(c => c is <= ' ' or > '~')) ||
            request.Secret is null && request.ClientId is not null) return ApiResults.Invalid();
        if (request.Secret is not null && !vault.Available) return ApiResults.Error("credential_key_unavailable", 503);

        await using var connection = await db.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (!await DirectorySql.LockAdminAsync(connection, transaction, db.Scope.OrganizationId, db.Scope.ProjectId, actor, ct))
            return ApiResults.Error("admin_required", 403);
        await DeclarativeTaskStore.LockProjectAsync(connection, transaction, db.Scope, true, ct);
        var version = await ReadVersionAsync(connection, transaction, id, request.ConnectionVersionId, ct);
        if (version is null) return Results.NotFound();
        if (request.Secret is not null && (!HttpTaskTrust.Allows(version) || version.Authentication.Type == "none" ||
            (version.Authentication.Type == "oauth2-client-credentials") != (request.ClientId is not null)))
            return ApiResults.Invalid();

        var next = request.ExpectedRevision + 1;
        var plaintext = request.Secret is null ? null : JsonSerializer.Serialize(new HttpTaskCredential(request.Secret, request.ClientId));
        if (plaintext is not null && Encoding.UTF8.GetByteCount(plaintext) > 4096) return ApiResults.Invalid();
        var ciphertext = plaintext is null ? null : vault.EncryptBound(
            HttpTaskTrust.CredentialAad(db.Scope, id, request.ConnectionVersionId, next, vault.KeyId), plaintext);

        await using var update = db.Command(connection, transaction, """
            UPDATE execution.http_connections
            SET credential_cipher=@cipher,credential_version=@version,credential_revision=@credential_revision,
                credential_key=@key,revision=@next
            WHERE org=@org AND project=@project AND id=@id AND revision=@expected
            RETURNING revision
            """, ("id", id), ("next", next), ("expected", request.ExpectedRevision));
        update.Parameters.Add("cipher", NpgsqlDbType.Bytea).Value = (object?)ciphertext ?? DBNull.Value;
        update.Parameters.Add("version", NpgsqlDbType.Uuid).Value = ciphertext is null ? DBNull.Value : request.ConnectionVersionId;
        update.Parameters.Add("credential_revision", NpgsqlDbType.Bigint).Value = ciphertext is null ? DBNull.Value : next;
        update.Parameters.Add("key", NpgsqlDbType.Text).Value = ciphertext is null ? DBNull.Value : vault.KeyId;
        if (await update.ExecuteScalarAsync(ct) is not long revision) return ApiResults.Conflict();
        await db.AuditAsync(connection, transaction, actor, "http.credential.changed", id, revision, ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { revision });
    }

    private async Task<HttpConnectionDefinition?> ReadVersionAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        Guid id, Guid version, CancellationToken ct)
    {
        await using var lookup = db.Command(connection, transaction, """
            SELECT digest,canonical_json FROM execution.http_connection_versions
            WHERE org=@org AND project=@project AND connection_id=@id AND version_id=@version
            """, ("id", id), ("version", version));
        await using var row = await lookup.ExecuteReaderAsync(ct);
        return await row.ReadAsync(ct) ? DeclarativeTaskStore.DecodeConnection(version, row.GetString(0), row.GetString(1)) : null;
    }

    private async Task<HttpOperationPublication?> InsertOperationAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, string actor, Guid version, HttpConnectionDefinition configuration,
        HttpOperationDefinition operation, CancellationToken ct)
    {
        var bound = new BoundHttpOperation(version, configuration.Reference, operation with
        {
            RequiredPathParameters = operation.RequiredPathParameters.Order(StringComparer.Ordinal).ToArray(),
            QueryParameters = operation.QueryParameters.Order(StringComparer.Ordinal).ToArray()
        });
        var pin = bound.Pin();
        var raw = DefinitionContent.Encode(bound);
        if (Encoding.UTF8.GetByteCount(raw) > 65_536) return null;
        await using var write = db.Command(connection, transaction, """
            INSERT INTO execution.http_operation_versions(org,project,version_id,connection_version,name,version,digest,canonical_json)
            VALUES(@org,@project,@id,@connection,@name,@version,@digest,@raw) ON CONFLICT DO NOTHING
            """, ("id", pin.Id), ("connection", version), ("name", operation.Name), ("version", operation.Version),
            ("digest", pin.Digest), ("raw", raw));
        if (await write.ExecuteNonQueryAsync(ct) == 1)
            await db.AuditAsync(connection, transaction, actor, "http.operation.published", pin.Id, null, ct);
        else
        {
            await using var check = db.Command(connection, transaction, """
                SELECT EXISTS(SELECT 1 FROM execution.http_operation_versions
                WHERE org=@org AND project=@project AND version_id=@id AND digest=@digest AND canonical_json=@raw)
                """, ("id", pin.Id), ("digest", pin.Digest), ("raw", raw));
            if ((bool?)await check.ExecuteScalarAsync(ct) != true) return null;
        }
        return new(pin.Id, pin.Digest);
    }

    private static bool ValidRevision(long value) => value is > 0 and < long.MaxValue;
}
