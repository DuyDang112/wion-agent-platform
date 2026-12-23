using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed class GetOperationsEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder project)
    {
        project.MapGet("/operations", async (ProjectOperationsReader reader, CancellationToken ct) =>
            Results.Ok(await reader.ReadAsync(ct)))
            .RequireAuthorization("operate")
            .WithTags("Operations")
            .Produces<ProjectOperationsSnapshot>();
    }
}
