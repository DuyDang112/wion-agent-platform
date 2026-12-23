using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface ISetRoleHandler : IHandler
{
    Task<Result<ProjectRole>> HandleAsync(
        Guid id,
        SetProjectRole request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class SetRoleHandler(GovernanceDbContext context) : ISetRoleHandler
{
    public async Task<Result<ProjectRole>> HandleAsync(
        Guid id,
        SetProjectRole request,
        string actor,
        CancellationToken cancellationToken)
    {
        if (id == Guid.Empty || !GovernanceRules.ValidRevision(request.ExpectedRevision, create: true))
        {
            return Result<ProjectRole>.Failure(GovernanceErrors.Invalid);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, actor, cancellationToken))
        {
            return Result<ProjectRole>.Failure(GovernanceErrors.AdminRequired);
        }

        var role = await context.Set<ProjectRolesRow>().SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (request.ExpectedRevision == 0 && role is null)
        {
            role = new ProjectRolesRow
            {
                Org = context.Scope.OrganizationId,
                Project = context.Scope.ProjectId,
                Id = id
            };
            context.Add(role);
        }
        else if (role is null || role.Revision != request.ExpectedRevision)
        {
            return Result<ProjectRole>.Failure(GovernanceErrors.Conflict);
        }

        role.Revision = request.ExpectedRevision + 1;
        role.Name = request.Name;
        role.Permissions = request.Permissions;
        context.Audit(actor, "role.updated", id, role.Revision);
        var committed = await context.CommitAsync(transaction, cancellationToken, "project_roles_pkey");
        return committed.IsSuccess
            ? Result<ProjectRole>.Success(new(id, role.Name, role.Permissions, role.Revision))
            : Result<ProjectRole>.Failure(committed.Error!);
    }
}
