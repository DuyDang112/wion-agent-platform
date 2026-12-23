using WionAgent.ControlPlane.Contracts.Definitions;

namespace WionAgent.ControlPlane.Deployment.Infrastructure;

internal static class PublicationDrafts
{
    internal static async Task<DefinitionDraftSnapshot?> LockAsync(
        PublicationSession session,
        DefinitionDraftSnapshot snapshot,
        bool update,
        CancellationToken cancellationToken)
    {
        if (snapshot.Scope != session.Scope)
        {
            return null;
        }

        const string select = """
            SELECT body,published_deployment,published_revision FROM control.drafts
            WHERE org=@org AND project=@project AND id=@id AND kind=@kind AND revision=@revision AND NOT archived
            """;
        await using var command = session.Command(select + (update ? " FOR UPDATE" : " FOR SHARE"),
            ("id", snapshot.Id), ("kind", snapshot.Kind), ("revision", snapshot.Revision));
        await using var row = await command.ExecuteReaderAsync(cancellationToken);
        if (!await row.ReadAsync(cancellationToken) || row.GetString(0) != snapshot.Body)
        {
            return null;
        }

        return snapshot with
        {
            PublishedDeployment = row.IsDBNull(1) ? null : row.GetGuid(1),
            PublishedRevision = row.IsDBNull(2) ? null : row.GetInt64(2)
        };
    }

    internal static async Task MarkWorkflowAsync(
        PublicationSession session,
        DefinitionDraftSnapshot draft,
        Guid deployment,
        CancellationToken cancellationToken)
    {
        await using var command = session.Command("""
            UPDATE control.drafts SET published_deployment=@deployment,published_revision=@revision
            WHERE org=@org AND project=@project AND id=@id AND revision=@revision
            """, ("id", draft.Id), ("deployment", deployment), ("revision", draft.Revision));
        if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
        {
            throw new InvalidOperationException("The locked workflow draft disappeared.");
        }
    }
}
