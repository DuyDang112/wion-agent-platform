using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.Runtime.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface IRevokeKnowledgeAccessHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        Guid id,
        Guid document,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class RevokeKnowledgeAccessHandler(GovernanceDbContext context) : IRevokeKnowledgeAccessHandler
{
    public async Task<Result<Unit>> HandleAsync(
        Guid id,
        Guid document,
        string actor,
        CancellationToken cancellationToken)
    {
        if (id == Guid.Empty || document == Guid.Empty || BootstrapProviderProfiles.IsProfile(id))
        {
            return Result<Unit>.Failure(GovernanceErrors.Invalid);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var target = context.Set<KnowledgeAccessRow>()
            .Where(row => row.DeploymentId == id && row.DocumentVersion == document);
        var changed = await target.Where(row => row.Enabled)
            .ExecuteUpdateAsync(update => update.SetProperty(row => row.Enabled, false), cancellationToken);
        if (changed == 0)
        {
            var revoked = await target.AnyAsync(row => !row.Enabled, cancellationToken);
            return revoked ? Result<Unit>.Success(default) : Result<Unit>.Failure(GovernanceErrors.Missing);
        }

        context.Audit(actor, "knowledge.revoked", document);
        return await context.CommitAsync(transaction, cancellationToken);
    }
}
