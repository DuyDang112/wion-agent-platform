using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Features;

internal interface ICreateServiceAccountHandler : IHandler
{
    Task<Result<IssuedServiceAccount>> HandleAsync(
        CreateServiceAccount request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class CreateServiceAccountHandler(GovernanceDbContext context) : ICreateServiceAccountHandler
{
    public async Task<Result<IssuedServiceAccount>> HandleAsync(
        CreateServiceAccount request,
        string actor,
        CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, actor, cancellationToken))
        {
            return Result<IssuedServiceAccount>.Failure(GovernanceErrors.AdminRequired);
        }

        var roleExists = await context.Set<ProjectRolesRow>()
            .AnyAsync(row => row.Id == request.RoleId, cancellationToken);
        if (!roleExists)
        {
            return Result<IssuedServiceAccount>.Failure(GovernanceErrors.Missing);
        }

        var credential = ServiceAccountTokens.Issue(context.Scope, request.Id);
        var now = await context.ReadClockAsync(cancellationToken);
        var row = new ServiceAccountsRow
        {
            Org = context.Scope.OrganizationId,
            Project = context.Scope.ProjectId,
            Id = request.Id,
            Name = request.Name,
            RoleId = request.RoleId,
            TokenHash = credential.Hash,
            Enabled = true,
            Revision = 1,
            ExpiresAt = now.AddDays(request.LifetimeDays)
        };
        context.Add(row);
        context.Audit(actor, "service_account.created", row.Id, row.Revision);

        var committed = await context.CommitAsync(transaction, cancellationToken, "service_accounts_pkey");
        return committed.IsSuccess
            ? Result<IssuedServiceAccount>.Success(new(row.ToInfo(), credential.Value))
            : Result<IssuedServiceAccount>.Failure(committed.Error!);
    }
}
