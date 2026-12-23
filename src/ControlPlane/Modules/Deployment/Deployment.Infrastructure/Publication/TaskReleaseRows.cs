using NpgsqlTypes;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Deployment.Infrastructure;

internal enum TaskReleaseStatus
{
    Created,
    Existing,
    Conflict
}

internal static class TaskReleaseRows
{
    internal static async Task<bool> ReferenceConflictsAsync(
        PublicationSession session,
        CapabilityDefinition capability,
        TaskPublication metadata,
        CancellationToken cancellationToken)
    {
        await using var command = session.Command("""
            SELECT EXISTS(SELECT 1 FROM execution.mcp_tools WHERE org=@org AND project=@project
                AND capability_json::jsonb->>'Reference'=@reference)
            OR EXISTS(SELECT 1 FROM execution.definition_keys WHERE org=@org AND project=@project
                AND kind='capability' AND name=@name AND version=@version AND version_id<>@id)
            """, ("reference", metadata.Reference), ("name", capability.Name),
            ("version", capability.Version), ("id", metadata.VersionId));
        return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    internal static async Task<TaskReleaseStatus> InsertAsync(
        PublicationSession session,
        DefinitionDraftSnapshot draft,
        CapabilityDefinition capability,
        string kind,
        Guid version,
        CancellationToken cancellationToken)
    {
        var operation = capability.TaskSpec!.Http;
        await using var insert = session.Command("""
            INSERT INTO execution.task_versions(org,project,capability_version,task_id,draft_revision,kind,connection_version,operation_version)
            VALUES(@org,@project,@version,@id,@revision,@kind,@connection,@operation) ON CONFLICT DO NOTHING
            """, ("version", version), ("id", draft.Id), ("revision", draft.Revision), ("kind", kind));
        insert.Parameters.Add("connection", NpgsqlDbType.Uuid).Value =
            (object?)operation?.ConnectionVersionId ?? DBNull.Value;
        insert.Parameters.Add("operation", NpgsqlDbType.Uuid).Value =
            (object?)operation?.OperationVersionId ?? DBNull.Value;
        if (await insert.ExecuteNonQueryAsync(cancellationToken) != 1)
        {
            await using var owner = session.Command("""
                SELECT task_id FROM execution.task_versions WHERE org=@org AND project=@project AND capability_version=@version
                """, ("version", version));
            return await owner.ExecuteScalarAsync(cancellationToken) is Guid id && id == draft.Id
                ? TaskReleaseStatus.Existing
                : TaskReleaseStatus.Conflict;
        }

        await using var permission = session.Command("""
            INSERT INTO execution.task_permissions(org,project,capability_version) VALUES(@org,@project,@version)
            """, ("version", version));
        await permission.ExecuteNonQueryAsync(cancellationToken);
        return TaskReleaseStatus.Created;
    }

    internal static async Task MarkDraftAsync(
        PublicationSession session,
        DefinitionDraftSnapshot draft,
        CancellationToken cancellationToken)
    {
        await using var mark = session.Command("""
            UPDATE control.drafts SET published_revision=@revision
            WHERE org=@org AND project=@project AND id=@id AND revision=@revision
            """, ("id", draft.Id), ("revision", draft.Revision));
        await mark.ExecuteNonQueryAsync(cancellationToken);
    }
}
