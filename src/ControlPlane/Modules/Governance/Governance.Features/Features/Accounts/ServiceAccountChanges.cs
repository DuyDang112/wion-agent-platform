using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;

namespace WionAgent.ControlPlane.Governance.Features;

internal static class ServiceAccountChanges
{
    internal static async Task<Result<IssuedServiceAccount>> ChangeServiceAccountAsync(
        this GovernanceDbContext context,
        Guid id,
        RotateServiceAccount request,
        bool revoke,
        string actor,
        CancellationToken cancellationToken)
    {
        if (id == Guid.Empty || !GovernanceRules.ValidRevision(request.ExpectedRevision) ||
            !revoke && !GovernanceRules.ValidCredentialLifetime(request.LifetimeDays))
        {
            return Result<IssuedServiceAccount>.Failure(GovernanceErrors.Invalid);
        }

        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        if (!await context.LockAdminAsync(transaction, actor, cancellationToken))
        {
            return Result<IssuedServiceAccount>.Failure(GovernanceErrors.AdminRequired);
        }

        var row = await context.Set<ServiceAccountsRow>().SingleOrDefaultAsync(
            row => row.Id == id && row.Revision == request.ExpectedRevision && row.Enabled, cancellationToken);
        if (row is null)
        {
            return Result<IssuedServiceAccount>.Failure(GovernanceErrors.Conflict);
        }

        var credential = ServiceAccountTokens.Issue(context.Scope, id);
        var now = await context.ReadClockAsync(cancellationToken);
        row.TokenHash = credential.Hash;
        row.Enabled = !revoke;
        row.Revision++;
        row.ExpiresAt = revoke ? now : now.AddDays(request.LifetimeDays);
        context.Audit(actor, revoke ? "service_account.revoked" : "service_account.rotated", id, row.Revision);

        var result = await context.CommitAsync(transaction, cancellationToken);
        return result.IsSuccess
            ? Result<IssuedServiceAccount>.Success(new(row.ToInfo(), credential.Value))
            : Result<IssuedServiceAccount>.Failure(result.Error!);
    }

    internal static ServiceAccountInfo ToInfo(this ServiceAccountsRow row) =>
        new(row.Id, row.Name, row.RoleId, row.Revision, row.Enabled, row.ExpiresAt);
}
