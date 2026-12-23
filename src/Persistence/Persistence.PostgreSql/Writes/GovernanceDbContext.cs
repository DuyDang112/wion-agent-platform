using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Configurations;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Tenancy;

namespace WionAgent.Persistence.PostgreSql.Writes;

public sealed class GovernanceDbContext : DbContext
{
    private GovernanceDbContext(
        DbContextOptions<GovernanceDbContext> options,
        ProjectScope scope) : base(options)
    {
        Scope = scope;
    }

    public ProjectScope Scope
    {
        get;
    }

    public Guid AccountId => Scope.ProjectId == Guid.Empty ? Scope.OrganizationId : Scope.ProjectId;

    public string AccountKind => Scope.ProjectId == Guid.Empty ? "org" : "project";

    public static GovernanceDbContext CreateScoped(
        NpgsqlDataSource source,
        ProjectScope scope,
        IEnumerable<IInterceptor> interceptors)
    {
        var options = new DbContextOptionsBuilder<GovernanceDbContext>()
            .UseNpgsql(source)
            .AddInterceptors(new ScopedConnectionInterceptor(scope))
            .AddInterceptors(interceptors)
            .Options;
        return new GovernanceDbContext(options, scope);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        GovernanceWriteGuard.Verify(this);
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(
        bool acceptAllChangesOnSuccess,
        CancellationToken cancellationToken = default)
    {
        GovernanceWriteGuard.Verify(this);
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    protected override void OnModelCreating(ModelBuilder model)
    {
        ConfigureDirectory(model);
        ConfigurePermissions(model);
        ConfigurePolicy(model);
        ConfigureBudgets(model);
        model.HasDbFunction(() => HasCustomMembership(default, default, default!))
            .HasName("has_custom_membership")
            .HasSchema("control");
    }

    public static bool HasCustomMembership(
        Guid organization,
        Guid project,
        string subject) => throw new InvalidOperationException("Use in an EF query.");

    private void ConfigureDirectory(ModelBuilder model)
    {
        var organizations = model.Entity<OrganizationsRow>();
        ControlMappings.ConfigureOrganizations(organizations);
        organizations.HasQueryFilter(row => row.Org == Scope.OrganizationId);

        var orgMembers = model.Entity<OrgMembersRow>();
        ControlMappings.ConfigureOrgMembers(orgMembers, includeRelationships: false);
        orgMembers.HasQueryFilter(row => row.Org == Scope.OrganizationId);

        var projectDirectory = model.Entity<ProjectDirectoryRow>();
        ControlMappings.ConfigureProjectDirectory(projectDirectory, includeRelationships: false);
        projectDirectory.HasQueryFilter(row => row.Org == Scope.OrganizationId &&
            (Scope.ProjectId == Guid.Empty || row.Project == Scope.ProjectId));

        var projectMembers = model.Entity<ProjectMembersRow>();
        ControlMappings.ConfigureProjectMembers(projectMembers, includeRelationships: false);
        projectMembers.HasQueryFilter(row => row.Org == Scope.OrganizationId &&
            (Scope.ProjectId == Guid.Empty || row.Project == Scope.ProjectId));

        var projects = model.Entity<ProjectsRow>();
        GovernanceMappings.ConfigureProjects(projects);
        projects.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var audit = model.Entity<AuditRow>();
        ControlMappings.ConfigureAudit(audit);
        audit.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);
    }

    private void ConfigurePermissions(ModelBuilder model)
    {
        var projectRoles = model.Entity<ProjectRolesRow>();
        ControlMappings.ConfigureProjectRoles(projectRoles, includeRelationships: false);
        projectRoles.Property(row => row.Revision).IsConcurrencyToken();
        projectRoles.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var roleBindings = model.Entity<RoleBindingsRow>();
        ControlMappings.ConfigureRoleBindings(roleBindings, includeRelationships: false);
        roleBindings.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var serviceAccounts = model.Entity<ServiceAccountsRow>();
        ControlMappings.ConfigureServiceAccounts(serviceAccounts, includeRelationships: false);
        serviceAccounts.Property(row => row.Revision).IsConcurrencyToken();
        serviceAccounts.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var toolPermissions = model.Entity<ToolPermissionsRow>();
        IntegrationsMappings.ConfigureToolPermissions(toolPermissions, includeRelationships: false);
        toolPermissions.Property(row => row.Revision).IsConcurrencyToken();
        toolPermissions.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var taskPermissions = model.Entity<TaskPermissionsRow>();
        IntegrationsMappings.ConfigureTaskPermissions(taskPermissions, includeRelationships: false);
        taskPermissions.Property(row => row.Revision).IsConcurrencyToken();
        taskPermissions.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var taskVersions = model.Entity<TaskVersionsRow>();
        IntegrationsMappings.ConfigureTaskVersions(taskVersions, includeRelationships: false);
        taskVersions.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var mcpTools = model.Entity<McpToolsRow>();
        IntegrationsMappings.ConfigureMcpTools(mcpTools, includeRelationships: false);
        mcpTools.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var httpConnections = model.Entity<HttpConnectionsRow>();
        IntegrationsMappings.ConfigureHttpConnections(httpConnections, includeRelationships: false);
        httpConnections.Property(row => row.Revision).IsConcurrencyToken();
        httpConnections.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var knowledgeAccess = model.Entity<KnowledgeAccessRow>();
        ExecutionMappings.ConfigureKnowledgeAccess(knowledgeAccess, includeRelationships: false);
        knowledgeAccess.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);
    }

    private void ConfigurePolicy(ModelBuilder model)
    {
        var projectSettings = model.Entity<ProjectSettingsRow>();
        GovernanceMappings.ConfigureProjectSettings(projectSettings, includeRelationships: false);
        projectSettings.Property(row => row.Revision).IsConcurrencyToken();
        projectSettings.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var platformModelCatalog = model.Entity<PlatformModelCatalogRow>();
        GovernanceMappings.ConfigurePlatformModelCatalog(platformModelCatalog);
        platformModelCatalog.Property(row => row.Revision).IsConcurrencyToken();

        var platformModelAudit = model.Entity<PlatformModelAuditRow>();
        GovernanceMappings.ConfigurePlatformModelAudit(platformModelAudit);

        var organizationModelAccess = model.Entity<OrganizationModelAccessRow>();
        GovernanceMappings.ConfigureOrganizationModelAccess(organizationModelAccess, includeRelationships: false);
        organizationModelAccess.Property(row => row.Revision).IsConcurrencyToken();
        organizationModelAccess.HasQueryFilter(row => row.Org == Scope.OrganizationId);

        var projectModelAccess = model.Entity<ProjectModelAccessRow>();
        GovernanceMappings.ConfigureProjectModelAccess(projectModelAccess, includeRelationships: false);
        projectModelAccess.Property(row => row.Revision).IsConcurrencyToken();
        projectModelAccess.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);
    }

    private void ConfigureBudgets(ModelBuilder model)
    {
        var budgetAccounts = model.Entity<BudgetAccountsRow>();
        FinOpsMappings.ConfigureBudgetAccounts(budgetAccounts);
        budgetAccounts.Property(row => row.LimitUsd).IsConcurrencyToken();
        budgetAccounts.HasQueryFilter(row => row.Org == Scope.OrganizationId &&
            row.Account == AccountId && row.Kind == AccountKind);

        var monthlyBudgets = model.Entity<MonthlyBudgetsRow>();
        FinOpsMappings.ConfigureMonthlyBudgets(monthlyBudgets, includeRelationships: false);
        monthlyBudgets.Property(row => row.Revision).IsConcurrencyToken();
        monthlyBudgets.HasQueryFilter(row => row.Org == Scope.OrganizationId &&
            row.Account == AccountId && row.Kind == AccountKind);
    }
}
