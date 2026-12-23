using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.Persistence.PostgreSql.Reads;

namespace WionAgent.ControlPlane.Definitions.Infrastructure;

internal sealed class DefinitionSnapshotReader(
    ControlReadDbContext context,
    ProjectScope scope) : IDefinitionSnapshotReader
{
    public Task<DefinitionDraftSnapshot?> ReadAsync(
        Guid id,
        string kind,
        long revision,
        CancellationToken cancellationToken) =>
        context.Scoped<DraftRow>()
            .Where(row => row.Id == id && row.Kind == kind && row.Revision == revision && !row.Archived)
            .Select(row => new DefinitionDraftSnapshot(
                scope, row.Id, row.Kind, row.Revision, row.Body, row.PublishedDeployment, row.PublishedRevision))
            .SingleOrDefaultAsync(cancellationToken);
}
