using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface ICreateOrganizationHandler : IHandler
{
    Task<Result<CreatedDirectoryEntry>> HandleAsync(
        CreateOrganization request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class CreateOrganizationHandler(GovernanceContextFactory factory) : ICreateOrganizationHandler
{
    public async Task<Result<CreatedDirectoryEntry>> HandleAsync(
        CreateOrganization request,
        string actor,
        CancellationToken cancellationToken)
    {
        await using var context = factory.Create(new ProjectScope(request.Id, Guid.Empty));
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        context.Add(new OrganizationsRow { Org = request.Id, Name = request.Name });

        var directory = await context.SaveAsync(cancellationToken, "organizations_pkey");
        if (!directory.IsSuccess)
        {
            return Result<CreatedDirectoryEntry>.Failure(directory.Error!);
        }

        context.Add(new OrgMembersRow { Org = request.Id, Subject = actor, Role = "admin" });
        context.Add(new BudgetAccountsRow
        {
            Org = request.Id,
            Account = request.Id,
            Kind = "org",
            LimitUsd = request.BudgetUsd
        });
        context.Audit(actor, "organization.created", request.Id);

        var initialized = await context.SaveAsync(cancellationToken);
        if (!initialized.IsSuccess)
        {
            return Result<CreatedDirectoryEntry>.Failure(initialized.Error!);
        }

        await context.SeedOrganizationAsync(transaction, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Result<CreatedDirectoryEntry>.Success(new(request.Id, $"/v1/organizations/{request.Id}"));
    }
}
