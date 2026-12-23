using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Planning;
using WionAgent.Workflow.Planning.Tasks;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure;

internal sealed record HttpTaskRoute(
    HttpConnectionDefinition Connection,
    BoundHttpOperation Operation,
    long Revision,
    bool CanDispatch,
    HttpTaskCredential? Credential,
    Uri? TokenEndpoint)
{
    public override string ToString() => "HTTP task route";
}

internal sealed class HttpTaskOperationResolver(
    NpgsqlDataSource db,
    ProviderCredentialVault vault,
    RunActivityAuthorizer authority)
{
    public async Task<HttpTaskRoute?> ResolveAsync(ExecutionScope activity, PinnedTaskDefinition task, CancellationToken ct)
    {
        if (task.Capability.TaskSpec?.Http is not { } pin)
        {
            return null;
        }

        var scope = activity.Project;
        await using var connection = await Db.OpenAsync(db, scope, ct);
        if (!await authority.CheckDbAsync(connection, null, activity, ct))
        {
            return null;
        }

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
            """,
            ("task", task.VersionId),
            ("connection", pin.ConnectionVersionId),
            ("operation", pin.OperationVersionId),
            ("digest", pin.OperationDigest));
        await using var row = await command.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct) ||
            DeclarativeTaskStore.DecodeConnection(pin.ConnectionVersionId, row.GetString(2), row.GetString(1)) is not { } configuration ||
            DecodeOperation(row.GetString(0), pin, task.Capability.ReadOnly) is not { } operation)
        {
            return null;
        }

        Uri? tokenEndpoint = null;
        var enabled = row.GetBoolean(5) && HttpTaskTrust.Allows(configuration, out tokenEndpoint);
        var authentication = configuration.Authentication.Type;
        var credential = enabled && authentication != "none" ? ReadCredential(row, scope, pin.ConnectionVersionId) : null;
        enabled &= authentication == "none" || credential?.Secret is { Length: > 0 } &&
            (authentication == "bearer" || credential.ClientId is { Length: > 0 });
        return new(configuration, operation, row.GetInt64(4), enabled, credential, tokenEndpoint);
    }

    private static BoundHttpOperation? DecodeOperation(string raw, HttpTaskSpec pin, bool readOnly)
    {
        try
        {
            var operation = JsonSerializer.Deserialize<BoundHttpOperation>(raw);
            if (operation is null || operation.Pin() != (pin.OperationVersionId, pin.OperationDigest) ||
                DefinitionContent.Encode(operation) != raw || operation.Operation.ReadOnly != readOnly)
            {
                return null;
            }

            HttpConnectionRules.ValidateOperation(operation.Operation);
            return operation;
        }
        catch (Exception error) when (error is JsonException or DefinitionException)
        {
            return null;
        }
    }

    private HttpTaskCredential? ReadCredential(NpgsqlDataReader row, ProjectScope scope, Guid version)
    {
        if (row.IsDBNull(6) || row.GetGuid(6) != version || row.IsDBNull(9))
        {
            return null;
        }

        var key = row.GetString(8);
        var binding = HttpTaskTrust.CredentialAad(scope, row.GetGuid(3), version, row.GetInt64(7), key);
        var clear = vault.DecryptBound(binding, key, row.GetFieldValue<byte[]>(9));
        try
        {
            return clear is null ? null : JsonSerializer.Deserialize<HttpTaskCredential>(clear);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
