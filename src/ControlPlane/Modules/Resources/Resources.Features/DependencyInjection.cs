using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Resources.Infrastructure;

namespace WionAgent.ControlPlane.Resources.Features;

public static class ResourcesModule
{
    public static IServiceCollection AddResourcesModule(
        this IServiceCollection services,
        Func<IServiceProvider, NpgsqlDataSource> controlSource,
        Func<IServiceProvider, ProjectScope> verifiedScope) =>
        services.AddResourcesInfrastructure(controlSource, verifiedScope)
            .AddVerticalSlices(typeof(ResourcesModule).Assembly);

    public static void MapPlatformResources(this IEndpointRouteBuilder routes) =>
        routes.MapVerticalSliceEndpoints(endpoint => endpoint is IPlatformResourceEndpoint);

    public static void MapOrganizationResources(this IEndpointRouteBuilder routes) =>
        routes.MapVerticalSliceEndpoints(endpoint => endpoint is IOrganizationResourceEndpoint);

    public static void MapProjectResources(this IEndpointRouteBuilder routes) =>
        routes.MapVerticalSliceEndpoints(endpoint => endpoint is IResourceEndpoint
            and not (IPlatformResourceEndpoint or IOrganizationResourceEndpoint));
}

public interface IResourceEndpoint : IApiEndpoint
{
}

public interface IPlatformResourceEndpoint : IResourceEndpoint
{
}

public interface IOrganizationResourceEndpoint : IResourceEndpoint
{
}
