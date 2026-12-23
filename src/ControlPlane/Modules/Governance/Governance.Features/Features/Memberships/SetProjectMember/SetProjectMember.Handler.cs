using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface ISetProjectMemberHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        SetMembership request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class SetProjectMemberHandler(GovernanceDbContext context) : ISetProjectMemberHandler
{
    public async Task<Result<Unit>> HandleAsync(
        SetMembership request,
        string actor,
        CancellationToken cancellationToken)
    {
        if (!GovernanceRules.ValidMembership(request.Subject, request.Role, organization: false))
        {
            return Result<Unit>.Failure(GovernanceErrors.Invalid);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, actor, cancellationToken))
        {
            return Result<Unit>.Failure(GovernanceErrors.AdminRequired);
        }

        var member = await context.Set<ProjectMembersRow>()
            .SingleOrDefaultAsync(row => row.Subject == request.Subject, cancellationToken);
        if (!await context.Set<ProjectDirectoryRow>().AnyAsync(cancellationToken))
        {
            return Result<Unit>.Failure(GovernanceErrors.Missing);
        }

        if (request.Role is null)
        {
            if (member is not null)
            {
                context.Remove(member);
            }
        }
        else if (member is null)
        {
            context.Add(new ProjectMembersRow
            {
                Org = context.Scope.OrganizationId,
                Project = context.Scope.ProjectId,
                Subject = request.Subject,
                Role = request.Role
            });
        }
        else
        {
            member.Role = request.Role;
        }

        context.Audit(
            actor,
            request.Role is null ? "membership.revoked" : "membership.granted",
            context.AccountId);
        return await context.CommitAsync(transaction, cancellationToken);
    }
}
