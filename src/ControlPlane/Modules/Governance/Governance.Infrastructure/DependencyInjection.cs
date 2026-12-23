using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Writes;

namespace WionAgent.ControlPlane.Governance.Infrastructure;

public static class GovernanceInfrastructureRegistration
{
    public static IServiceCollection AddGovernanceInfrastructure(
        this IServiceCollection services,
        Func<IServiceProvider, NpgsqlDataSource> source,
        Func<IServiceProvider, ProjectScope> scope)
    {
        services.TryAddScoped(provider => new GovernanceContextFactory(
            source(provider), provider.GetServices<IInterceptor>()));
        services.TryAddScoped(provider =>
            provider.GetRequiredService<GovernanceContextFactory>().Create(scope(provider)));
        services.TryAddSingleton(provider => new ProjectAccessReader(source(provider)));
        services.TryAddSingleton(provider => new ServiceAccountAuthenticator(source(provider)));
        return services;
    }
}

public sealed class GovernanceContextFactory(
    NpgsqlDataSource source,
    IEnumerable<IInterceptor> interceptors)
{
    public GovernanceDbContext Create(ProjectScope scope) =>
        GovernanceDbContext.CreateScoped(source, scope, interceptors);
}
