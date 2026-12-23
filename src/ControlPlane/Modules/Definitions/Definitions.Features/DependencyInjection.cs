using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Definitions.Infrastructure;

namespace WionAgent.ControlPlane.Definitions.Features;

public static class DefinitionsModule
{
    public static IServiceCollection AddDefinitionsModule(
        this IServiceCollection services,
        Func<IServiceProvider, NpgsqlDataSource> controlSource) =>
        services.AddDefinitionsInfrastructure(controlSource)
            .AddVerticalSlices(typeof(DefinitionsModule).Assembly);

    public static void MapProjectDefinitions(this IEndpointRouteBuilder routes) =>
        routes.MapVerticalSliceEndpoints(endpoint => endpoint.GetType().Assembly == typeof(DefinitionsModule).Assembly);
}
