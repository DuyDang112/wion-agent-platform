using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface ISetPlatformModelEnabledHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        Guid id,
        SetModelVersionEnabled request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class SetPlatformModelEnabledHandler(GovernanceDbContext context) : ISetPlatformModelEnabledHandler
{
    public async Task<Result<Unit>> HandleAsync(
        Guid id,
        SetModelVersionEnabled request,
        string actor,
        CancellationToken cancellationToken)
    {
        if (id == Guid.Empty || !GovernanceRules.ValidRevision(request.ExpectedRevision))
        {
            return Result<Unit>.Failure(GovernanceErrors.Invalid);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.LockModelAsync(transaction, id, cancellationToken);
        var row = await context.Set<PlatformModelCatalogRow>()
            .SingleOrDefaultAsync(
                row => row.ModelVersion == id && row.Revision == request.ExpectedRevision,
                cancellationToken);
        if (row is null)
        {
            return Result<Unit>.Failure(GovernanceErrors.Conflict);
        }

        row.Enabled = request.Enabled;
        row.Revision++;
        context.Add(new PlatformModelAuditRow
        {
            Actor = actor,
            Action = request.Enabled ? "enabled" : "disabled",
            ModelVersion = id,
            Revision = row.Revision
        });
        return await context.CommitAsync(transaction, cancellationToken);
    }
}
