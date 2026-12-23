using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using WionAgent.Persistence.PostgreSql.Entities;

namespace WionAgent.Persistence.PostgreSql.Writes;

public sealed partial class ResourcesDbContext
{
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        CheckWrites();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        CheckWrites();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    private void CheckWrites()
    {
        foreach (var entry in ChangeTracker.Entries().Where(IsWrite))
        {
            var allowed = entry.Entity switch
            {
                PlatformModelCatalogRow or PlatformModelAuditRow =>
                    Scope.OrganizationId == Guid.Empty && Scope.ProjectId == Guid.Empty && entry.State == EntityState.Added,
                OrganizationModelProvidersRow =>
                    Scope.OrganizationId != Guid.Empty && Scope.ProjectId == Guid.Empty &&
                    InOrganization(entry) && IsInsertOrUpdate(entry),
                AuditRow =>
                    Scope.OrganizationId != Guid.Empty && InProject(entry) && entry.State == EntityState.Added,
                HttpConnectionsRow or McpConnectionsRow =>
                    Scope.ProjectId != Guid.Empty && InProject(entry) && IsInsertOrUpdate(entry),
                HttpConnectionVersionsRow or HttpOperationVersionsRow or McpServersRow or McpToolsRow or McpOauthStatesRow =>
                    Scope.ProjectId != Guid.Empty && InProject(entry) && entry.State == EntityState.Added,
                _ => false
            };

            if (!allowed)
            {
                throw new InvalidOperationException("Resource writes must preserve scope and version ownership.");
            }
        }
    }

    private bool InProject(EntityEntry entry) =>
        InOrganization(entry) && entry.Property("Project").CurrentValue is Guid project && project == Scope.ProjectId;

    private bool InOrganization(EntityEntry entry) =>
        entry.Property("Org").CurrentValue is Guid org && org == Scope.OrganizationId;

    private static bool IsInsertOrUpdate(EntityEntry entry) => entry.State is EntityState.Added or EntityState.Modified;

    private static bool IsWrite(EntityEntry entry) =>
        entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted;
}
