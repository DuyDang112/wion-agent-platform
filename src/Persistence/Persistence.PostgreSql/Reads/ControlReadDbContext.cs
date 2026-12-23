using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata.Conventions;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Tenancy;
using Tables = WionAgent.Persistence.PostgreSql.Entities;

namespace WionAgent.Persistence.PostgreSql.Reads;

public sealed class ControlReadDbContext(
    DbContextOptions<ControlReadDbContext> options,
    ProjectScope scope) : DbContext(options)
{
    private static readonly Lazy<IModel> Canonical = new(() =>
    {
        var model = NpgsqlConventionSetBuilder.CreateModelBuilder();
        PlatformModel.Configure(model);
        return model.FinalizeModel();
    });

    public static DbContextOptions<ControlReadDbContext> CreateScopedOptions(
        NpgsqlDataSource source,
        ProjectScope scope,
        IEnumerable<IInterceptor> interceptors) =>
        new DbContextOptionsBuilder<ControlReadDbContext>()
            .UseNpgsql(source)
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking)
            .AddInterceptors(new ScopedConnectionInterceptor(scope))
            .AddInterceptors(interceptors)
            .Options;

    public IQueryable<T> Scoped<T>() where T : ScopedRow =>
        Set<T>().Where(row => row.Org == scope.OrganizationId && row.Project == scope.ProjectId);

    public IQueryable<BudgetRow> ProjectBudget() => Set<BudgetRow>()
        .Where(row => row.Org == scope.OrganizationId && row.Account == scope.ProjectId && row.Kind == "project");

    public override int SaveChanges(bool acceptAllChangesOnSuccess) =>
        throw new InvalidOperationException("The Control Plane context supports read queries only.");

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("The Control Plane context supports read queries only.");

    protected override void OnModelCreating(ModelBuilder model)
    {
        Map<DraftRow, Tables.DraftsRow>(model);
        Map<VersionRow, Tables.PublishedVersionsRow>(model);
        Map<DeploymentRow, Tables.DeploymentsRow>(model);
        Map<DeploymentAccessRow, Tables.DeploymentAccessRow>(model);
        Map<AuditRow, Tables.AuditRow>(model);
        Map<RunRow, Tables.RunsRow>(model);
        Map<KnowledgeAccessRow, Tables.KnowledgeAccessRow>(model);
        Map<ConversationRow, Tables.AgentConversationsRow>(model);
        Map<UsageRow, Tables.UsageLedgerRow>(model);
        Map<BudgetRow, Tables.BudgetAccountsRow>(model);
        Map<HttpConnectionRow, Tables.HttpConnectionsRow>(model);
        Map<TaskCatalogVersionRow, Tables.TaskVersionsRow>(model);
        Map<DefinitionKeyReadRow, Tables.DefinitionKeysRow>(model);
        Map<TaskPermissionReadRow, Tables.TaskPermissionsRow>(model);
        Map<McpToolVersionReadRow, Tables.McpToolsRow>(model);
        Map<ToolPermissionReadRow, Tables.ToolPermissionsRow>(model);
        PostgresJsonText.Configure(model);
    }

    private static void Map<TRead, TTable>(ModelBuilder model)
        where TRead : class
        where TTable : class
    {
        var table = Canonical.Value.FindEntityType(typeof(TTable))!;
        var view = model.Entity<TRead>();
        view.HasBaseType((Type?)null);
        view.HasNoKey().ToView(table.GetTableName()!, table.GetSchema());
        foreach (var property in view.Metadata.GetProperties())
        {
            var column = table.FindProperty(property.Name)
                ?? throw new InvalidOperationException(
                    $"Projection property {property.Name} is missing from {table.Name}.");
            var storeType = column.FindAnnotation(RelationalAnnotationNames.ColumnType)?.Value as string
                ?? throw new InvalidOperationException(
                    $"Column {table.Name}.{property.Name} has no explicit store type.");
            var projection = view.Property(property.Name)
                .HasColumnName(column.GetColumnName()!)
                .HasColumnType(storeType)
                .IsRequired(!column.IsNullable);

            if (column.GetPrecision() is { } precision)
            {
                if (column.GetScale() is { } scale)
                {
                    projection.HasPrecision(precision, scale);
                }
                else
                {
                    projection.HasPrecision(precision);
                }
            }
        }
    }
}
