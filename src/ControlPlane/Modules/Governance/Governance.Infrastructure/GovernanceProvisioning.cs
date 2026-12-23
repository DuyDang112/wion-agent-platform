using Microsoft.EntityFrameworkCore.Storage;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Infrastructure;

public static class GovernanceProvisioning
{
    public static Task SeedOrganizationAsync(
        this GovernanceDbContext context,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken) =>
        ModelEntitlementProvisioner.SeedOrganizationAsync(
            GovernanceTransaction.Connection(context),
            GovernanceTransaction.Transaction(transaction),
            context.Scope,
            includeReal: false,
            cancellationToken);

    public static async Task SeedProjectAsync(
        this GovernanceDbContext context,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        var connection = GovernanceTransaction.Connection(context);
        var dbTransaction = GovernanceTransaction.Transaction(transaction);
        await DemoPublisher.SeedProfilesAsync(connection, dbTransaction, context.Scope, cancellationToken);
        await ModelEntitlementProvisioner.SeedProjectAsync(
            connection, dbTransaction, context.Scope, includeReal: false, cancellationToken);
    }
}
