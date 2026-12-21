using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Workflow.Compiler;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Api;

internal sealed class TaskRegistryCommands(ControlDatabase db, SaveDraft drafts, BusinessCatalog catalog)
{
    public async Task<IResult> ValidateAsync(TaskDefinition request, CancellationToken ct)
    {
        try
        {
            await using var connection = await db.OpenAsync(ct);
            await using var transaction = await connection.BeginTransactionAsync(ct);
            await DeclarativeTaskStore.LockProjectAsync(connection, transaction, db.Scope, false, ct);
            return Results.Ok(Describe(await CompileAsync(connection, transaction, request, ct)));
        }
        catch (DefinitionException error) { return ApiResults.DefinitionRejected(error); }
    }

    public async Task<IResult> SaveAsync(SaveTaskDraft request, string actor, CancellationToken ct)
    {
        if (request.Definition is null || request.Definition.Kind == "mcp") return ApiResults.Invalid();
        await using (var connection = await db.OpenAsync(ct))
        await using (var transaction = await connection.BeginTransactionAsync(ct))
        {
            try
            {
                await DeclarativeTaskStore.LockProjectAsync(connection, transaction, db.Scope, false, ct);
                _ = await CompileAsync(connection, transaction, request.Definition, ct);
            }
            catch (DefinitionException error) { return ApiResults.DefinitionRejected(error); }
        }
        return await drafts.TaskAsync(request, actor, ct);
    }

    public async Task<IResult> PublishAsync(Guid id, long revision, string actor, CancellationToken ct)
    {
        if (id == Guid.Empty || revision < 1) return ApiResults.Invalid();
        if (!DeclarativeTaskStore.PublicationEnabled) return ApiResults.Error("task_publication_disabled", 403);
        await using var connection = await db.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await DeclarativeTaskStore.LockProjectAsync(connection, transaction, db.Scope, true, ct);
        TaskDefinition definition;
        await using (var draft = db.Command(connection, transaction, """
            SELECT body FROM control.drafts WHERE org=@org AND project=@project AND id=@id AND kind='task'
                AND revision=@revision AND NOT archived FOR UPDATE
            """, ("id", id), ("revision", revision)))
        {
            if (await draft.ExecuteScalarAsync(ct) is not string raw) return ApiResults.Conflict();
            definition = JsonSerializer.Deserialize<TaskDefinition>(raw, DraftJson.Options)!;
        }
        if (definition is null || definition.Kind == "mcp") return ApiResults.Invalid();

        try
        {
            var capability = await CompileAsync(connection, transaction, definition, ct);
            var metadata = Describe(capability);
            if (catalog.Capabilities.Any(registered => registered.Reference == metadata.Reference))
                return ApiResults.Conflict();
            await using (var registered = db.Command(connection, transaction, """
                SELECT EXISTS(SELECT 1 FROM execution.mcp_tools WHERE org=@org AND project=@project
                    AND capability_json::jsonb->>'Reference'=@reference)
                """, ("reference", metadata.Reference)))
                if ((bool?)await registered.ExecuteScalarAsync(ct) == true) return ApiResults.Conflict();
            await using (var existing = db.Command(connection, transaction, """
                SELECT version_id FROM execution.definition_keys WHERE org=@org AND project=@project
                    AND kind='capability' AND name=@name AND version=@version
                """, ("name", capability.Name), ("version", capability.Version)))
                if (await existing.ExecuteScalarAsync(ct) is Guid other && other != metadata.VersionId)
                    return ApiResults.Conflict();

            await DefinitionPublisher.PublishCapabilityInTransactionAsync(connection, transaction, db.Scope, capability, ct);
            var operation = capability.TaskSpec!.Http;
            bool inserted;
            await using (var insert = db.Command(connection, transaction, """
                INSERT INTO execution.task_versions(org,project,capability_version,task_id,draft_revision,kind,connection_version,operation_version)
                VALUES(@org,@project,@version,@id,@revision,@kind,@connection,@operation) ON CONFLICT DO NOTHING
                """, ("version", metadata.VersionId), ("id", id), ("revision", revision), ("kind", definition.Kind)))
            {
                insert.Parameters.Add("connection", NpgsqlDbType.Uuid).Value = (object?)operation?.ConnectionVersionId ?? DBNull.Value;
                insert.Parameters.Add("operation", NpgsqlDbType.Uuid).Value = (object?)operation?.OperationVersionId ?? DBNull.Value;
                inserted = await insert.ExecuteNonQueryAsync(ct) == 1;
            }
            if (!inserted)
            {
                await using var owner = db.Command(connection, transaction, """
                    SELECT task_id FROM execution.task_versions WHERE org=@org AND project=@project AND capability_version=@version
                    """, ("version", metadata.VersionId));
                if (await owner.ExecuteScalarAsync(ct) is not Guid taskId || taskId != id) return ApiResults.Conflict();
            }
            else
            {
                await using var permission = db.Command(connection, transaction, """
                    INSERT INTO execution.task_permissions(org,project,capability_version) VALUES(@org,@project,@version)
                    """, ("version", metadata.VersionId));
                await permission.ExecuteNonQueryAsync(ct);
                await db.AuditAsync(connection, transaction, actor, "task.published", metadata.VersionId, revision, ct);
            }

            await using (var mark = db.Command(connection, transaction, """
                UPDATE control.drafts SET published_revision=@revision
                WHERE org=@org AND project=@project AND id=@id AND revision=@revision
                """, ("id", id), ("revision", revision)))
                await mark.ExecuteNonQueryAsync(ct);
            await transaction.CommitAsync(ct);
            return Results.Ok(metadata);
        }
        catch (DefinitionException error) { return ApiResults.DefinitionRejected(error); }
    }

    public async Task<IResult> SetPermissionAsync(Guid id, SetTaskPermission request, string actor, CancellationToken ct)
    {
        if (id == Guid.Empty || request.ExpectedRevision is < 1 or long.MaxValue) return ApiResults.Invalid();
        await using var connection = await db.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        if (!await DirectorySql.LockAdminAsync(connection, transaction, db.Scope.OrganizationId, db.Scope.ProjectId, actor, ct))
            return ApiResults.Error("admin_required", 403);
        await DeclarativeTaskStore.LockProjectAsync(connection, transaction, db.Scope, true, ct);
        await using var update = db.Command(connection, transaction, """
            UPDATE execution.task_permissions SET enabled=@enabled,revision=revision+1
            WHERE org=@org AND project=@project AND capability_version=@id AND revision=@expected RETURNING revision
            """, ("id", id), ("enabled", request.Enabled), ("expected", request.ExpectedRevision));
        if (await update.ExecuteScalarAsync(ct) is not long revision) return ApiResults.Conflict();
        await db.AuditAsync(connection, transaction, actor, "task.permission.changed", id, revision, ct);
        await transaction.CommitAsync(ct);
        return Results.Ok(new { revision });
    }

    private async Task<CapabilityDefinition> CompileAsync(NpgsqlConnection connection, NpgsqlTransaction transaction,
        TaskDefinition definition, CancellationToken ct)
    {
        if (definition?.Spec is null) throw new DefinitionException("Task specification required.");
        BoundHttpOperation? operation = null;
        CapabilityDefinition? mcp = null;
        if (definition.Kind == "http" && definition.Spec is { ConnectionRef: { } service, OperationRef: { } reference })
            operation = await DeclarativeTaskStore.ResolveOperationAsync(connection, transaction, db.Scope, service, reference, ct);
        if (definition.Kind == "mcp" && definition.Spec.ToolRef is { } tool)
        {
            var tools = await McpRegistry.ReadCapabilitiesAsync(connection, transaction, db.Scope, [tool], ct);
            if (tools.Length == 1) mcp = tools[0];
        }
        return TaskCompiler.Normalize(definition, operation, mcp);
    }

    private static TaskPublication Describe(CapabilityDefinition capability)
    {
        var pin = DefinitionContent.Pin(capability);
        return new(pin.Id, pin.Digest, capability.Reference);
    }
}
