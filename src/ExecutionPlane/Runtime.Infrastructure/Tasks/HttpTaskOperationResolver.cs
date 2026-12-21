using System.Text.Json;
using Npgsql;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Compiler;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure;

internal sealed record HttpTaskRoute(HttpConnectionDefinition Connection, BoundHttpOperation Operation,
    long Revision, bool CanDispatch, HttpTaskCredential? Credential)
{
    public override string ToString() => "HTTP task route";
}

internal sealed class HttpTaskOperationResolver(NpgsqlDataSource db, ProviderCredentialVault vault, RunActivityAuthorizer authority)
{
    public async Task<HttpTaskRoute?> ResolveAsync(ToolRequest request, PinnedTaskDefinition task, CancellationToken ct)
    {
        if (task.Capability.TaskSpec?.Http is not { } pin || task.VersionId != request.ToolVersionId) return null;
        var scope = request.Scope.Project;
        await using var connection = await Db.OpenAsync(db, scope, ct);
        if (!await authority.CheckDbAsync(connection, null, request.Scope, ct)) return null;
        await using var command = Db.Command(connection, null, scope, Guid.Empty, """
            SELECT o.canonical_json,v.canonical_json,v.digest,c.id,c.revision,
                   c.enabled AND p.enabled,c.credential_version,c.credential_revision,
                   CASE WHEN c.enabled AND p.enabled THEN c.credential_key END,
                   CASE WHEN c.enabled AND p.enabled THEN c.credential_cipher END
            FROM execution.task_versions t
            JOIN execution.task_permissions p USING(org,project,capability_version)
            JOIN execution.http_operation_versions o ON (t.org,t.project,t.operation_version)=(o.org,o.project,o.version_id)
            JOIN execution.http_connection_versions v ON (o.org,o.project,o.connection_version)=(v.org,v.project,v.version_id)
            JOIN execution.http_connections c ON (v.org,v.project,v.connection_id)=(c.org,c.project,c.id)
            WHERE t.org=@org AND t.project=@project AND t.capability_version=@task
                AND t.connection_version=@connection AND o.version_id=@operation AND o.digest=@digest
            """, ("task", task.VersionId), ("connection", pin.ConnectionVersionId),
            ("operation", pin.OperationVersionId), ("digest", pin.OperationDigest));
        await using var row = await command.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct) ||
            DeclarativeTaskStore.DecodeConnection(pin.ConnectionVersionId, row.GetString(2), row.GetString(1)) is not { } configuration)
            return null;

        var raw = row.GetString(0);
        try
        {
            var operation = JsonSerializer.Deserialize<BoundHttpOperation>(raw);
            if (operation is null || operation.Pin() != (pin.OperationVersionId, pin.OperationDigest) ||
                DefinitionContent.Encode(operation) != raw ||
                operation.Operation.ReadOnly != task.Capability.ReadOnly) return null;
            HttpConnectionRules.ValidateOperation(operation.Operation);

            bool enabled = row.GetBoolean(5) && DeclarativeTaskStore.PublicationEnabled && HttpTaskTrust.Allows(configuration);
            HttpTaskCredential? credential = null;
            if (enabled && configuration.Authentication.Type != "none" && !row.IsDBNull(6) &&
                row.GetGuid(6) == pin.ConnectionVersionId && !row.IsDBNull(9))
            {
                var key = row.GetString(8);
                var clear = vault.DecryptBound(HttpTaskTrust.CredentialAad(scope, row.GetGuid(3), pin.ConnectionVersionId,
                    row.GetInt64(7), key), key, row.GetFieldValue<byte[]>(9));
                if (clear is not null)
                {
                    try { credential = JsonSerializer.Deserialize<HttpTaskCredential>(clear); }
                    catch (JsonException) { /* An unusable credential denies a fresh dispatch. */ }
                }
            }
            enabled &= configuration.Authentication.Type == "none" ||
                credential?.Secret is { Length: > 0 } &&
                (configuration.Authentication.Type == "bearer" || credential.ClientId is { Length: > 0 });
            return new(configuration, operation, row.GetInt64(4), enabled, credential);
        }
        catch (Exception error) when (error is JsonException or DefinitionException) { return null; }
    }
}
