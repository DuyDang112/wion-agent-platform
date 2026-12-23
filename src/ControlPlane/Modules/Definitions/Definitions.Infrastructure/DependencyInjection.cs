using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.Persistence.PostgreSql.Reads;
using WionAgent.Persistence.PostgreSql.Writes;

namespace WionAgent.ControlPlane.Definitions.Infrastructure;

public static class DefinitionsInfrastructureRegistration
{
    public static IServiceCollection AddDefinitionsInfrastructure(
        this IServiceCollection services,
        Func<IServiceProvider, NpgsqlDataSource> controlSource)
    {
        services.TryAddScoped(provider =>
        {
            var scope = provider.GetRequiredService<ProjectScope>();
            return new ControlReadDbContext(
                ControlReadDbContext.CreateScopedOptions(
                    controlSource(provider),
                    scope,
                    provider.GetServices<IInterceptor>()),
                scope);
        });

        services.TryAddScoped(provider => ControlWriteDbContext.CreateScoped(
            controlSource(provider),
            provider.GetRequiredService<ProjectScope>(),
            provider.GetServices<IInterceptor>()));

        services.TryAddScoped<IDefinitionSnapshotReader, DefinitionSnapshotReader>();
        services.TryAddSingleton<IDefinitionCatalog, DefinitionCatalog>();
        return services;
    }
}
