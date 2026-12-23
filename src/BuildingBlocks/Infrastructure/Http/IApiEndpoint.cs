using Microsoft.AspNetCore.Routing;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>
/// Maps a stateless endpoint into the route group that supplies its scope and policies.
/// </summary>
public interface IApiEndpoint
{
    void MapEndpoint(IEndpointRouteBuilder routes);
}
