using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Configurations;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Tenancy;

namespace WionAgent.Persistence.PostgreSql.Writes;

public sealed class ControlWriteDbContext : DbContext
{
    private readonly ProjectScope scope;

    private ControlWriteDbContext(
        DbContextOptions<ControlWriteDbContext> options,
        ProjectScope scope) : base(options)
    {
        this.scope = scope;
    }

    public DbSet<DraftsRow> Drafts => Set<DraftsRow>();

    public DbSet<AuditRow> Audit => Set<AuditRow>();

    /// <summary>
    /// Opens the write context on a Control-role connection bound to a verified project scope.
    /// </summary>
    public static async Task<ControlWriteDbContext> OpenAsync(
        NpgsqlDataSource source,
        ProjectScope scope,
        CancellationToken cancellationToken)
    {
        if (scope.OrganizationId == Guid.Empty || scope.ProjectId == Guid.Empty)
        {
            throw new ArgumentException("A verified project scope is required.", nameof(scope));
        }

        var connection = await ScopedPostgresConnection.OpenAsync(source, scope, cancellationToken);
        try
        {
            var options = new DbContextOptionsBuilder<ControlWriteDbContext>()
                .UseNpgsql(connection, contextOwnsConnection: true)
                .Options;
            return new ControlWriteDbContext(options, scope);
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    public static ControlWriteDbContext CreateScoped(
        NpgsqlDataSource source,
        ProjectScope scope,
        IEnumerable<IInterceptor> interceptors)
    {
        if (scope.OrganizationId == Guid.Empty || scope.ProjectId == Guid.Empty)
        {
            throw new ArgumentException("A verified project scope is required.", nameof(scope));
        }

        var options = new DbContextOptionsBuilder<ControlWriteDbContext>()
            .UseNpgsql(source)
            .AddInterceptors(new ScopedConnectionInterceptor(scope))
            .AddInterceptors(interceptors)
            .Options;
        return new ControlWriteDbContext(options, scope);
    }

    public Task<DateTimeOffset> ReadDraftTimestampAsync(CancellationToken cancellationToken) =>
        Database.SqlQuery<DateTimeOffset>($"""SELECT clock_timestamp() AS "Value" """)
            .SingleAsync(cancellationToken);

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

    protected override void OnModelCreating(ModelBuilder model)
    {
        var drafts = model.Entity<DraftsRow>();
        ControlMappings.ConfigureDrafts(drafts, includeRelationships: false);
        drafts.Property(row => row.Revision).IsConcurrencyToken();
        drafts.HasQueryFilter(row => row.Org == scope.OrganizationId && row.Project == scope.ProjectId);

        var audit = model.Entity<AuditRow>();
        ControlMappings.ConfigureAudit(audit);
        audit.HasQueryFilter(row => row.Org == scope.OrganizationId && row.Project == scope.ProjectId);
    }

    private void CheckWrites()
    {
        ChangeTracker.DetectChanges();
        foreach (var entry in ChangeTracker.Entries<DraftsRow>())
        {
            if (entry.State is EntityState.Added or EntityState.Modified &&
                entry.Entity.Org == scope.OrganizationId &&
                entry.Entity.Project == scope.ProjectId &&
                !entry.Property(row => row.PublishedDeployment).IsModified &&
                !entry.Property(row => row.PublishedRevision).IsModified &&
                (entry.State != EntityState.Added ||
                    entry.Entity.PublishedDeployment is null && entry.Entity.PublishedRevision is null))
            {
                continue;
            }

            if (entry.State != EntityState.Unchanged)
            {
                throw new InvalidOperationException("Draft changes must preserve project scope and publication state.");
            }
        }

        foreach (var entry in ChangeTracker.Entries<AuditRow>())
        {
            if (entry.State != EntityState.Unchanged &&
                (entry.State != EntityState.Added || entry.Entity.Org != scope.OrganizationId ||
                    entry.Entity.Project != scope.ProjectId))
            {
                throw new InvalidOperationException("Audit is append-only within the current project.");
            }
        }
    }
}
