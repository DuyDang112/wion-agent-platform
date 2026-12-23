using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Governance.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Features;

public static class GovernanceModule
{
    public static IServiceCollection AddGovernanceModule(
        this IServiceCollection services,
        Func<IServiceProvider, NpgsqlDataSource> source,
        Func<IServiceProvider, ProjectScope> scope) =>
        services.AddGovernanceInfrastructure(source, scope)
            .AddVerticalSlices(typeof(GovernanceModule).Assembly);

    public static void MapDirectoryGovernance(this IEndpointRouteBuilder routes) =>
        routes.MapVerticalSliceEndpoints(endpoint => endpoint is IDirectoryGovernanceEndpoint);

    public static void MapPlatformGovernance(this IEndpointRouteBuilder routes) =>
        routes.MapVerticalSliceEndpoints(endpoint => endpoint is IPlatformGovernanceEndpoint);

    public static void MapProjectGovernance(this IEndpointRouteBuilder routes) =>
        routes.MapVerticalSliceEndpoints(endpoint => endpoint is IGovernanceEndpoint
            and not (IDirectoryGovernanceEndpoint or IPlatformGovernanceEndpoint));
}

public interface IGovernanceEndpoint : IApiEndpoint
{
}

public interface IDirectoryGovernanceEndpoint : IGovernanceEndpoint
{
}

public interface IPlatformGovernanceEndpoint : IGovernanceEndpoint
{
}
