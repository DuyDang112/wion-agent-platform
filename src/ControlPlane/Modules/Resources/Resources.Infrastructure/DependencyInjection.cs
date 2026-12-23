using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Resources.Infrastructure;

public static class ResourcesInfrastructureRegistration
{
    public static IServiceCollection AddResourcesInfrastructure(
        this IServiceCollection services,
        Func<IServiceProvider, NpgsqlDataSource> controlSource,
        Func<IServiceProvider, ProjectScope> verifiedScope)
    {
        services.TryAddScoped(provider => ResourcesDbContext.CreateScoped(
            controlSource(provider),
            verifiedScope(provider),
            provider.GetServices<IInterceptor>()));
        services.TryAddScoped<IResourceAdministration, ResourceAdministration>();
        services.TryAddScoped<McpConnectionMutation>();
        services.TryAddScoped<McpToolRegistration>();
        services.TryAddScoped<McpResourceDiscovery>();
        services.TryAddScoped<McpDiscoveryRouteReader>();
        services.TryAddScoped<McpResourceOAuth>();
        services.TryAddScoped<McpOAuthState>();
        services.TryAddSingleton(_ => new ConnectorTransport(McpEgress.CreateClient()));
        services.TryAddSingleton<McpConnector>();
        services.TryAddSingleton(_ => new McpClientCredentialsTokenClient(McpEgress.CreateClient()));
        services.TryAddSingleton(_ => new McpOAuthTokenEndpoint(McpEgress.CreateClient()));
        services.TryAddSingleton<McpRefreshStore>();
        return services;
    }
}
