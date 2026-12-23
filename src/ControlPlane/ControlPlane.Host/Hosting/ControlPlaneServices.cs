using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Host.Adapters;
using WionAgent.ControlPlane.Host.OpenApi;
using WionAgent.Persistence.PostgreSql.Tenancy;
using WionAgent.ControlPlane.Host.Security;
using WionAgent.ControlPlane.Definitions.Features;
using WionAgent.ControlPlane.Deployment.Features;
using WionAgent.ControlPlane.Governance.Features;
using WionAgent.ControlPlane.Governance.Infrastructure;
using WionAgent.ControlPlane.Resources.Features;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Host.Hosting;

internal static class ControlPlaneServices
{
    internal static void AddControlPlane(this WebApplicationBuilder builder)
    {
        var config = builder.Configuration;
        if (ProductionConfiguration.Enabled && config["WION_AUTH_MODE"] != "oidc")
        {
            throw new InvalidOperationException("The production Control Plane requires OIDC.");
        }

        builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 65_536);
        var services = builder.Services;
        services.AddControlPlaneHttp();
        services.AddPostgreSqlExecutionStore(PostgreSqlRegistration.ConnectionString, "operator");
        Access.Configure(services, config);
        services.AddHttpContextAccessor();
        services.AddSingleton<IdentityDiscoveryReadiness>();

        var connection = config["WION_CONTROL_CONNECTION"]
            ?? throw new InvalidOperationException("Configure scoped WION_CONTROL_CONNECTION.");
        ProductionConfiguration.ValidateDatabase(connection);
        services.AddSingleton(_ => new ControlDataSource(connection));
        services.AddHostedService<ControlSchemaStartup>();
        services.AddScoped<ProjectScope>(provider => provider.GetRequiredService<ProjectScopeSelection>().Scope
            ?? throw new InvalidOperationException("Project scope not bound."));

        services.AddDefinitionsModule(ControlSource);
        services.AddResourcesModule(ControlSource, ResourceRequestScope.ResolveScope);
        services.AddScoped<IGovernanceRequestAccess, GovernanceRequestAccess>();
        services.AddGovernanceModule(ControlSource, GovernanceRequestAccess.ResolveScope);
        services.AddDeploymentModule(ControlSource);

        services.AddSingleton(_ => ProviderCredentialVault.Load());
        services.AddControlPlaneOpenApi();
    }

    private static NpgsqlDataSource ControlSource(IServiceProvider provider) =>
        provider.GetRequiredService<ControlDataSource>().Source;
}
