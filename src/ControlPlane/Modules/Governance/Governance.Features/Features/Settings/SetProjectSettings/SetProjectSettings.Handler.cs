using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface ISetProjectSettingsHandler : IHandler
{
    Task<Result<ProjectSettings>> HandleAsync(
        ProjectSettings request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class SetProjectSettingsHandler(GovernanceDbContext context) : ISetProjectSettingsHandler
{
    public async Task<Result<ProjectSettings>> HandleAsync(
        ProjectSettings request,
        string actor,
        CancellationToken cancellationToken)
    {
        var policy = request.ToPolicy();
        if (!policy.IsValid)
        {
            return Result<ProjectSettings>.Failure(GovernanceErrors.Invalid);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, actor, cancellationToken))
        {
            return Result<ProjectSettings>.Failure(GovernanceErrors.AdminRequired);
        }

        await context.LockProjectPolicyAsync(transaction, cancellationToken);
        var row = await context.Set<ProjectSettingsRow>().SingleOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return Result<ProjectSettings>.Failure(GovernanceErrors.Conflict);
        }

        var changed = policy.ChangeFrom(row.Revision);
        if (!changed.IsSuccess)
        {
            return Result<ProjectSettings>.Failure(changed.Error!);
        }

        row.Apply(changed.Value);
        context.Audit(actor, "project.settings.updated", context.Scope.ProjectId);
        var committed = await context.CommitAsync(transaction, cancellationToken);
        return committed.IsSuccess
            ? Result<ProjectSettings>.Success(row.ToResponse())
            : Result<ProjectSettings>.Failure(committed.Error!);
    }
}
