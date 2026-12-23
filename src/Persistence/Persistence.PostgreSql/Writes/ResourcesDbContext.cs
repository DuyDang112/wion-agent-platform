using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Configurations;
using WionAgent.Persistence.PostgreSql.Entities;
using PostgresJsonText = WionAgent.Persistence.PostgreSql.Reads.PostgresJsonText;
using WionAgent.Persistence.PostgreSql.Tenancy;

namespace WionAgent.Persistence.PostgreSql.Writes;

public sealed partial class ResourcesDbContext : DbContext
{
    private readonly NpgsqlDataSource source;

    private ResourcesDbContext(
        DbContextOptions<ResourcesDbContext> options,
        NpgsqlDataSource source,
        ProjectScope scope) : base(options)
    {
        this.source = source;
        Scope = scope;
    }

    public ProjectScope Scope
    {
        get;
    }

    public static ResourcesDbContext CreateScoped(
        NpgsqlDataSource source,
        ProjectScope scope,
        IEnumerable<IInterceptor> interceptors)
    {
        var options = new DbContextOptionsBuilder<ResourcesDbContext>()
            .UseNpgsql(source)
            .AddInterceptors(new ScopedConnectionInterceptor(scope))
            .AddInterceptors(interceptors)
            .Options;
        return new ResourcesDbContext(options, source, scope);
    }

    public Task<NpgsqlConnection> OpenPeerAsync(CancellationToken cancellationToken) =>
        ScopedPostgresConnection.OpenAsync(source, Scope, cancellationToken);

    protected override void OnModelCreating(ModelBuilder model)
    {
        ConfigureHttp(model);
        ConfigureMcp(model);
        ConfigureModels(model);
        ConfigureProjectData(model);
        PostgresJsonText.Configure(model);
        ResourceDatabaseClock.Configure(model);
    }

    private void ConfigureHttp(ModelBuilder model)
    {
        var connections = model.Entity<HttpConnectionsRow>();
        IntegrationsMappings.ConfigureHttpConnections(connections, includeRelationships: false);
        connections.Property(row => row.Revision).IsConcurrencyToken();
        connections.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var versions = model.Entity<HttpConnectionVersionsRow>();
        IntegrationsMappings.ConfigureHttpConnectionVersions(versions, includeRelationships: true);
        versions.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var operations = model.Entity<HttpOperationVersionsRow>();
        IntegrationsMappings.ConfigureHttpOperationVersions(operations, includeRelationships: true);
        operations.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);
    }

    private void ConfigureMcp(ModelBuilder model)
    {
        var servers = model.Entity<McpServersRow>();
        IntegrationsMappings.ConfigureMcpServers(servers, includeRelationships: false);
        servers.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var connections = model.Entity<McpConnectionsRow>();
        IntegrationsMappings.ConfigureMcpConnections(connections, includeRelationships: false);
        connections.Property(row => row.Revision).IsConcurrencyToken();
        connections.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var tools = model.Entity<McpToolsRow>();
        IntegrationsMappings.ConfigureMcpTools(tools, includeRelationships: false);
        tools.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var permissions = model.Entity<ToolPermissionsRow>();
        IntegrationsMappings.ConfigureToolPermissions(permissions, includeRelationships: false);
        permissions.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var oauth = model.Entity<McpOauthStatesRow>();
        IntegrationsMappings.ConfigureMcpOauthStates(oauth, includeRelationships: false);
        oauth.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);
    }

    private void ConfigureModels(ModelBuilder model)
    {
        GovernanceMappings.ConfigurePlatformModelCatalog(model.Entity<PlatformModelCatalogRow>());
        GovernanceMappings.ConfigurePlatformModelAudit(model.Entity<PlatformModelAuditRow>());

        var provider = model.Entity<OrganizationModelProvidersRow>();
        IntegrationsMappings.ConfigureOrganizationModelProviders(provider, includeRelationships: false);
        provider.Property(row => row.Revision).IsConcurrencyToken();
        provider.HasQueryFilter(row => row.Org == Scope.OrganizationId);

        var organization = model.Entity<OrganizationModelAccessRow>();
        GovernanceMappings.ConfigureOrganizationModelAccess(organization, includeRelationships: false);
        organization.HasQueryFilter(row => row.Org == Scope.OrganizationId);

        var project = model.Entity<ProjectModelAccessRow>();
        GovernanceMappings.ConfigureProjectModelAccess(project, includeRelationships: false);
        project.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);
    }

    private void ConfigureProjectData(ModelBuilder model)
    {
        var settings = model.Entity<ProjectSettingsRow>();
        GovernanceMappings.ConfigureProjectSettings(settings, includeRelationships: false);
        settings.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var definitions = model.Entity<DefinitionKeysRow>();
        GovernanceMappings.ConfigureDefinitionKeys(definitions, includeRelationships: false);
        definitions.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var tasks = model.Entity<TaskVersionsRow>();
        IntegrationsMappings.ConfigureTaskVersions(tasks, includeRelationships: false);
        tasks.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);

        var audit = model.Entity<AuditRow>();
        ControlMappings.ConfigureAudit(audit);
        audit.HasQueryFilter(row => row.Org == Scope.OrganizationId && row.Project == Scope.ProjectId);
    }
}
