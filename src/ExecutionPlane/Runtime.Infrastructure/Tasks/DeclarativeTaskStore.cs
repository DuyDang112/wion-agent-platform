using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Workflow.Compiler;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure;

public static class DeclarativeTaskStore
{
    public static bool PublicationEnabled => Environment.GetEnvironmentVariable("WION_ENABLE_DECLARATIVE_TASKS") == "true";

    public static async Task LockProjectAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        ProjectScope scope, bool exclusive, CancellationToken ct)
    {
        var sql = exclusive
            ? "SELECT pg_advisory_xact_lock(hashtextextended(@org::text || ':' || @project::text,1810))"
            : "SELECT pg_advisory_xact_lock_shared(hashtextextended(@org::text || ':' || @project::text,1810))";
        await using var command = Db.Command(connection, transaction, scope, Guid.Empty, sql);
        await command.ExecuteNonQueryAsync(ct);
    }

    public static async Task<BoundHttpOperation?> ResolveOperationAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, ProjectScope scope, string connectionRef, string operationRef, CancellationToken ct)
    {
        if (!TaskCompiler.ValidReference(connectionRef) || !TaskCompiler.ValidReference(operationRef)) return null;
        var connectionParts = connectionRef.Split('@');
        var operationParts = operationRef.Split('@');
        await using var command = Db.Command(connection, transaction, scope, Guid.Empty, """
            SELECT o.version_id,o.digest,o.canonical_json,v.version_id,v.digest,v.canonical_json
            FROM execution.http_operation_versions o
            JOIN execution.http_connection_versions v ON (o.org,o.project,o.connection_version)=(v.org,v.project,v.version_id)
            JOIN execution.http_connections c ON (v.org,v.project,v.connection_id)=(c.org,c.project,c.id)
            WHERE o.org=@org AND o.project=@project AND c.name=@connection_name AND v.version=@connection_version
                AND o.name=@operation_name AND o.version=@operation_version AND c.enabled
                AND (v.canonical_json::jsonb->'Authentication'->>'Type'='none' OR c.credential_version=v.version_id)
            """, ("connection_name", connectionParts[0]), ("connection_version", int.Parse(connectionParts[1], System.Globalization.CultureInfo.InvariantCulture)),
            ("operation_name", operationParts[0]), ("operation_version", int.Parse(operationParts[1], System.Globalization.CultureInfo.InvariantCulture)));
        await using var row = await command.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct) || ReadOperation(row) is not { } operation ||
            DecodeConnection(row.GetGuid(3), row.GetString(4), row.GetString(5)) is not { } configuration ||
            !HttpTaskTrust.Allows(configuration) || operation.ConnectionVersionId != row.GetGuid(3) ||
            operation.ConnectionRef != configuration.Reference) return null;
        return operation;
    }

    internal static async Task<bool> VerifyOperationPinAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction,
        ProjectScope scope, HttpTaskSpec pin, CancellationToken ct)
    {
        await using var command = Db.Command(connection, transaction, scope, Guid.Empty, """
            SELECT o.version_id,o.digest,o.canonical_json,v.digest,v.canonical_json
            FROM execution.http_operation_versions o
            JOIN execution.http_connection_versions v ON (o.org,o.project,o.connection_version)=(v.org,v.project,v.version_id)
            WHERE o.org=@org AND o.project=@project AND o.version_id=@operation AND o.digest=@digest
                AND o.connection_version=@connection
            """, ("operation", pin.OperationVersionId), ("digest", pin.OperationDigest), ("connection", pin.ConnectionVersionId));
        await using var row = await command.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct) || ReadOperation(row) is not { } operation) return false;
        var config = DecodeConnection(pin.ConnectionVersionId, row.GetString(3), row.GetString(4));
        return config is not null && operation.ConnectionVersionId == pin.ConnectionVersionId &&
            operation.ConnectionRef == config.Reference;
    }

    public static HttpConnectionDefinition? DecodeConnection(Guid id, string digest, string raw)
    {
        if (DefinitionContent.Digest(raw) != digest || DefinitionContent.Id(raw) != id) return null;
        try
        {
            var value = JsonSerializer.Deserialize<HttpConnectionDefinition>(raw);
            if (value is not { Operations.Length: 0 } || DefinitionContent.Encode(value) != raw) return null;
            _ = HttpConnectionRules.Validate(value);
            return value;
        }
        catch (Exception error) when (error is JsonException or DefinitionException) { return null; }
    }

    public static async Task<CapabilityDefinition?> ReadGrantedVersionAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        ProjectScope scope, Guid id, string digest, CancellationToken ct)
    {
        var capability = await CapabilityReader.ReadPublishedAsync(connection, transaction, scope, id, digest, ct);
        return capability?.TaskSpec is not null && TaskCompiler.CanonicalKind(capability) is not null &&
            await AllowsAsync(connection, transaction, scope, id, capability, ct) ? capability : null;
    }

    internal static async Task<bool> AllowsWorkflowAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        ProjectScope scope, CompiledWorkflowPlan plan, CancellationToken ct)
    {
        foreach (var node in plan.Nodes.Where(node => node.TaskKind is not null).OrderBy(node => node.CapabilityVersionId))
        {
            if (await CapabilityReader.ReadAsync(connection, transaction, scope, node, ct) is not { } capability ||
                node.CapabilityVersionId is not { } id) return false;
            if (node.TaskKind == TaskKind.Mcp)
            {
                if (!await McpRegistry.AllowsAsync(connection, transaction, scope, id, capability.HandlerKey!, ct)) return false;
            }
            else if (!await AllowsAsync(connection, transaction, scope, id, capability, ct)) return false;
        }
        return true;
    }

    internal static async Task<bool> AllowsAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction,
        ProjectScope scope, Guid version, CapabilityDefinition capability, CancellationToken ct, long connectionRevision = 0)
    {
        if (capability.TaskSpec is null) return false;
        var pin = capability.TaskSpec.Http;
        await using var command = Db.Command(connection, transaction, scope, Guid.Empty, """
            SELECT EXISTS(
                SELECT 1 FROM execution.task_permissions p
                JOIN execution.task_versions t USING(org,project,capability_version)
                LEFT JOIN execution.http_operation_versions o ON (t.org,t.project,t.operation_version)=(o.org,o.project,o.version_id)
                LEFT JOIN execution.http_connection_versions v ON (t.org,t.project,t.connection_version)=(v.org,v.project,v.version_id)
                LEFT JOIN execution.http_connections c ON (v.org,v.project,v.connection_id)=(c.org,c.project,c.id)
                WHERE p.org=@org AND p.project=@project AND p.capability_version=@id AND p.enabled
                    AND ((NOT @http AND t.operation_version IS NULL) OR
                        (@http AND o.version_id=@operation AND o.digest=@digest AND v.version_id=@connection AND c.enabled
                         AND (@revision=0 OR c.revision=@revision)
                         AND (v.canonical_json::jsonb->'Authentication'->>'Type'='none' OR c.credential_version=v.version_id)))
            )
            """, ("id", version), ("http", pin is not null), ("operation", pin?.OperationVersionId ?? Guid.Empty),
            ("digest", pin?.OperationDigest ?? ""), ("connection", pin?.ConnectionVersionId ?? Guid.Empty),
            ("revision", connectionRevision));
        return (bool)(await command.ExecuteScalarAsync(ct))!;
    }

    private static BoundHttpOperation? ReadOperation(NpgsqlDataReader row)
    {
        var raw = row.GetString(2);
        if (DefinitionContent.Digest(raw) != row.GetString(1) || DefinitionContent.Id(raw) != row.GetGuid(0)) return null;
        try
        {
            var operation = JsonSerializer.Deserialize<BoundHttpOperation>(raw);
            if (operation is null || DefinitionContent.Encode(operation) != raw) return null;
            HttpConnectionRules.ValidateOperation(operation.Operation);
            return operation;
        }
        catch (Exception error) when (error is JsonException or DefinitionException) { return null; }
    }
}
