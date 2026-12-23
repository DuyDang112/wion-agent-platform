using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IRenameProjectHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        RenameDirectoryEntry request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class RenameProjectHandler(GovernanceDbContext context) : IRenameProjectHandler
{
    public async Task<Result<Unit>> HandleAsync(
        RenameDirectoryEntry request,
        string actor,
        CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, actor, cancellationToken))
        {
            return Result<Unit>.Failure(GovernanceErrors.AdminRequired);
        }

        var row = await context.Set<ProjectDirectoryRow>().SingleOrDefaultAsync(cancellationToken);
        if (row is null || row.Name != request.ExpectedName)
        {
            return Result<Unit>.Failure(GovernanceErrors.Conflict);
        }

        row.Name = request.Name;
        context.Audit(actor, "project.renamed", row.Project);
        return await context.CommitAsync(transaction, cancellationToken);
    }
}
