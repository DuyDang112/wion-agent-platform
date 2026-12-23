using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using WionAgent.Persistence.PostgreSql.Entities;

namespace WionAgent.Persistence.PostgreSql.Writes;

internal static class GovernanceWriteGuard
{
    internal static void Verify(GovernanceDbContext context)
    {
        foreach (var entry in context.ChangeTracker.Entries().Where(IsWrite))
        {
            var allowed = entry.Entity switch
            {
                PlatformModelCatalogRow => IsPlatform(context) && entry.State == EntityState.Modified &&
                    OnlyChanges(entry, nameof(PlatformModelCatalogRow.Enabled), nameof(PlatformModelCatalogRow.Revision)),
                PlatformModelAuditRow => IsPlatform(context) && entry.State == EntityState.Added,
                OrganizationsRow or OrgMembersRow or OrganizationModelAccessRow =>
                    IsOrganization(context) && HasOrganization(context, entry),
                BudgetAccountsRow budget => HasOrganization(context, entry) && budget.Account == context.AccountId &&
                    budget.Kind == context.AccountKind && entry.State == EntityState.Added &&
                    budget.ReservedUsd == 0 && budget.SpentUsd == 0 && !budget.Blocked,
                MonthlyBudgetsRow monthly => HasOrganization(context, entry) && monthly.Account == context.AccountId &&
                    monthly.Kind == context.AccountKind && ValidMonthlyChange(entry, monthly),
                AuditRow => !IsPlatform(context) && HasProjectScope(context, entry) && entry.State == EntityState.Added,
                ProjectSettingsRow => IsProject(context) && HasProjectScope(context, entry) &&
                    entry.State == EntityState.Modified,
                ProjectsRow => IsProject(context) && HasProjectScope(context, entry) && entry.State == EntityState.Added,
                ProjectModelAccessRow => IsProject(context) && HasProjectScope(context, entry) &&
                    entry.State != EntityState.Deleted && OnlyChanges(entry, "Enabled", "Revision"),
                HttpConnectionsRow => IsProject(context) && HasProjectScope(context, entry) &&
                    entry.State == EntityState.Modified && OnlyChanges(entry, "Enabled", "Revision"),
                ProjectDirectoryRow or ProjectMembersRow or ProjectRolesRow or RoleBindingsRow or ServiceAccountsRow
                    or TaskPermissionsRow or ToolPermissionsRow => IsProject(context) && HasProjectScope(context, entry),
                _ => false
            };

            if (!allowed)
            {
                throw new InvalidOperationException("Governance writes must preserve authority and accounting ownership.");
            }
        }
    }

    private static bool IsPlatform(GovernanceDbContext context) =>
        context.Scope.OrganizationId == Guid.Empty && context.Scope.ProjectId == Guid.Empty;

    private static bool IsOrganization(GovernanceDbContext context) =>
        context.Scope.OrganizationId != Guid.Empty && context.Scope.ProjectId == Guid.Empty;

    private static bool IsProject(GovernanceDbContext context) =>
        context.Scope.OrganizationId != Guid.Empty && context.Scope.ProjectId != Guid.Empty;

    private static bool HasProjectScope(
        GovernanceDbContext context,
        EntityEntry entry) =>
        HasOrganization(context, entry) &&
        entry.Property("Project").CurrentValue is Guid project && project == context.Scope.ProjectId;

    private static bool HasOrganization(
        GovernanceDbContext context,
        EntityEntry entry) =>
        entry.Property("Org").CurrentValue is Guid org && org == context.Scope.OrganizationId;

    private static bool ValidMonthlyChange(
        EntityEntry entry,
        MonthlyBudgetsRow row) =>
        entry.State == EntityState.Added && row.SpentUsd == 0 && row.ReservedUsd == 0 ||
        entry.State == EntityState.Modified && OnlyChanges(entry, "LimitUsd", "Revision");

    private static bool OnlyChanges(
        EntityEntry entry,
        params string[] properties) =>
        entry.Properties.All(property => !property.IsModified || properties.Contains(property.Metadata.Name));

    private static bool IsWrite(EntityEntry entry) =>
        entry.State is EntityState.Added or EntityState.Deleted or EntityState.Modified;
}
