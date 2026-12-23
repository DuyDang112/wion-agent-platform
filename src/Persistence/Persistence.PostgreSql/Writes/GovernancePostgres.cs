using Microsoft.EntityFrameworkCore;
using WionAgent.Persistence.PostgreSql.Entities;

namespace WionAgent.Persistence.PostgreSql.Writes;

public static class GovernancePostgres
{
    public static Task<DateTimeOffset> ReadClockAsync(
        this GovernanceDbContext context,
        CancellationToken cancellationToken) =>
        context.Database.SqlQuery<DateTimeOffset>($"""SELECT clock_timestamp() AS "Value" """)
            .SingleAsync(cancellationToken);

    public static async Task<bool> LockLifetimeBudgetAsync(
        this GovernanceDbContext context,
        CancellationToken cancellationToken)
    {
        // The runtime holds the same lifetime row before applying a monthly reservation.
        var accounts = await context.Database.SqlQuery<Guid>($"""
            SELECT account AS "Value" FROM execution.budget_accounts
            WHERE org={context.Scope.OrganizationId} AND kind={context.AccountKind} AND account={context.AccountId}
            FOR UPDATE
            """).ToListAsync(cancellationToken);
        return accounts.Count == 1;
    }

    public static Task<bool> AssignWorkerTemplatesAsync(
        this GovernanceDbContext context,
        CancellationToken cancellationToken) =>
        context.Database.SqlQuery<bool>($"""
            SELECT execution.assign_worker_templates({context.Scope.OrganizationId},{context.Scope.ProjectId}) AS "Value"
            """).SingleAsync(cancellationToken);

    public static Task<List<OrganizationDirectorySnapshot>> ListOrganizationsAsync(
        this GovernanceDbContext context,
        string actor,
        int offset,
        int limit,
        CancellationToken cancellationToken) =>
        context.Database.SqlQuery<OrganizationDirectorySnapshot>($"""
            SELECT org AS "Id", name AS "Name", created_at AS "CreatedAt"
            FROM control.list_organizations({actor},{offset},{limit})
            """).ToListAsync(cancellationToken);

    public static Task<List<MonthlyProjectCostSnapshot>> ListMonthlyProjectCostsAsync(
        this GovernanceDbContext context,
        DateOnly month,
        int offset,
        int limit,
        CancellationToken cancellationToken) =>
        context.Database.SqlQuery<MonthlyProjectCostSnapshot>($"""
            SELECT project AS "ProjectId", name AS "Name", limit_usd AS "LimitUsd", reserved_usd AS "ReservedUsd",
              spent_usd AS "SpentUsd", revision AS "Revision"
            FROM control.monthly_project_costs({context.Scope.OrganizationId},{month},{offset},{limit})
            """).ToListAsync(cancellationToken);

    public static async Task<bool> CopyModelSnapshotsAsync(
        this GovernanceDbContext context,
        PlatformModelCatalogRow model,
        CancellationToken cancellationToken)
    {
        await context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO execution.published_versions(org,project,version_id,kind,digest,canonical_json)
            VALUES ({context.Scope.OrganizationId},{context.Scope.ProjectId},{model.ModelVersion},'model',{model.ModelDigest},{model.ModelJson}),
              ({context.Scope.OrganizationId},{context.Scope.ProjectId},{model.PriceVersion},'price',{model.PriceDigest},{model.PriceJson})
            ON CONFLICT DO NOTHING
            """, cancellationToken);

        var matches = await context.Database.SqlQuery<int>($"""
            SELECT count(*)::int AS "Value" FROM execution.published_versions
            WHERE org={context.Scope.OrganizationId} AND project={context.Scope.ProjectId}
                AND ((version_id={model.ModelVersion} AND kind='model' AND digest={model.ModelDigest}
                    AND canonical_json={model.ModelJson})
                OR (version_id={model.PriceVersion} AND kind='price' AND digest={model.PriceDigest}
                    AND canonical_json={model.PriceJson}))
            """).SingleAsync(cancellationToken);
        return matches == 2;
    }
}

public sealed record OrganizationDirectorySnapshot(
    Guid Id,
    string Name,
    DateTimeOffset CreatedAt);

public sealed record MonthlyProjectCostSnapshot(
    Guid ProjectId,
    string Name,
    decimal? LimitUsd,
    decimal ReservedUsd,
    decimal SpentUsd,
    long Revision);
