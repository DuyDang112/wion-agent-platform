using Microsoft.EntityFrameworkCore;
using WionAgent.Persistence.PostgreSql.Reads;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IListDeploymentKnowledgeHandler : IHandler
{
    Task<Result<KnowledgeAccessSummary[]>> HandleAsync(
        Guid id,
        CancellationToken cancellationToken);
}

internal sealed class ListDeploymentKnowledgeHandler(ControlReadDbContext context) : IListDeploymentKnowledgeHandler
{
    public async Task<Result<KnowledgeAccessSummary[]>> HandleAsync(
        Guid id,
        CancellationToken cancellationToken)
    {
        var rows = await context.Scoped<KnowledgeAccessRow>()
            .AsNoTracking()
            .Where(row => row.DeploymentId == id)
            .OrderBy(row => row.DocumentVersion)
            .Take(100)
            .Select(row => new KnowledgeAccessSummary(row.DocumentVersion, row.Digest, row.Enabled))
            .ToArrayAsync(cancellationToken);

        return Result<KnowledgeAccessSummary[]>.Success(rows);
    }
}
