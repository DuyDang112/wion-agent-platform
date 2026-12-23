using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Definitions.Domain;
using WionAgent.Persistence.PostgreSql.Entities;

namespace WionAgent.ControlPlane.Definitions.Features;

internal static class DraftMappingExtensions
{
    internal static Draft ToDomain(this DraftsRow row) =>
        Draft.Rehydrate(row.Id, new DraftContent(row.Kind, row.Name, row.Body), row.Revision, row.Archived);

    internal static DraftsRow ToRow(
        this Draft draft,
        ProjectScope scope) =>
        new()
        {
            Org = scope.OrganizationId,
            Project = scope.ProjectId,
            Id = draft.Id,
            Kind = draft.Content.Kind,
            Name = draft.Content.Name!,
            Body = draft.Content.Json,
            Revision = draft.Revision
        };

    internal static void ApplyEdit(
        this DraftsRow row,
        Draft draft,
        DateTimeOffset updatedAt)
    {
        row.Name = draft.Content.Name!;
        row.Body = draft.Content.Json;
        row.Revision = draft.Revision;
        row.UpdatedAt = updatedAt;
    }

    internal static AuditRow ToAudit(
        this DraftsRow row,
        string actor,
        string action) =>
        new()
        {
            Org = row.Org,
            Project = row.Project,
            Id = Guid.NewGuid(),
            Actor = actor,
            Action = action,
            TargetId = row.Id,
            Revision = row.Revision
        };
}
