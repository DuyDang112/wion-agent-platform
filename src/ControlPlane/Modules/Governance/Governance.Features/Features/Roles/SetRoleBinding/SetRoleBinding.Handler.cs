using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface ISetRoleBindingHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        RoleBinding request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class SetRoleBindingHandler(GovernanceDbContext context) : ISetRoleBindingHandler
{
    public async Task<Result<Unit>> HandleAsync(
        RoleBinding request,
        string actor,
        CancellationToken cancellationToken)
    {
        if (request.RoleId == Guid.Empty)
        {
            return Result<Unit>.Failure(GovernanceErrors.Invalid);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, actor, cancellationToken))
        {
            return Result<Unit>.Failure(GovernanceErrors.AdminRequired);
        }

        if (request.RoleId is { } id &&
            !await context.Set<ProjectRolesRow>().AnyAsync(row => row.Id == id, cancellationToken))
        {
            return Result<Unit>.Failure(GovernanceErrors.Missing);
        }

        var binding = await context.Set<RoleBindingsRow>()
            .SingleOrDefaultAsync(row => row.Subject == request.Subject, cancellationToken);
        if (request.RoleId is not { } role)
        {
            if (binding is not null)
            {
                context.Remove(binding);
            }
        }
        else if (binding is null)
        {
            context.Add(new RoleBindingsRow
            {
                Org = context.Scope.OrganizationId,
                Project = context.Scope.ProjectId,
                Subject = request.Subject,
                RoleId = role
            });
        }
        else
        {
            binding.RoleId = role;
        }

        context.Audit(actor, request.RoleId is null ? "role.unbound" : "role.bound",
            request.RoleId ?? context.Scope.ProjectId);
        return await context.CommitAsync(transaction, cancellationToken);
    }
}
