using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Deployment.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

public static class DeploymentModule
{
    public static IServiceCollection AddDeploymentModule(
        this IServiceCollection services,
        Func<IServiceProvider, NpgsqlDataSource> source) =>
        services.AddDeploymentInfrastructure(source)
            .AddVerticalSlices(typeof(DeploymentModule).Assembly);

    public static void MapProjectDeployment(this IEndpointRouteBuilder routes) =>
        routes.MapVerticalSliceEndpoints(endpoint => endpoint.GetType().Assembly == typeof(DeploymentModule).Assembly);
}
