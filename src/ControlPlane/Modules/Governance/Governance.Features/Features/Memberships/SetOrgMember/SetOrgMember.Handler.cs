using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface ISetOrgMemberHandler : IHandler
{
    Task<Result<Unit>> HandleAsync(
        SetMembership request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class SetOrgMemberHandler(GovernanceDbContext context) : ISetOrgMemberHandler
{
    public async Task<Result<Unit>> HandleAsync(
        SetMembership request,
        string actor,
        CancellationToken cancellationToken)
    {
        if (!GovernanceRules.ValidMembership(request.Subject, request.Role, organization: true))
        {
            return Result<Unit>.Failure(GovernanceErrors.Invalid);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, actor, cancellationToken))
        {
            return Result<Unit>.Failure(GovernanceErrors.AdminRequired);
        }

        var member = await context.Set<OrgMembersRow>()
            .SingleOrDefaultAsync(row => row.Subject == request.Subject, cancellationToken);
        if (!GovernanceRules.CanChangeOrganizationAdmin(
            member?.Role,
            request.Role,
            await context.Set<OrgMembersRow>().AnyAsync(
                row => row.Subject != request.Subject && row.Role == "admin", cancellationToken)))
        {
            return Result<Unit>.Failure(new Error(
                "last_organization_admin", "Organization requires an administrator.", ErrorKind.Conflict));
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
            context.Add(new OrgMembersRow
            {
                Org = context.Scope.OrganizationId,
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
