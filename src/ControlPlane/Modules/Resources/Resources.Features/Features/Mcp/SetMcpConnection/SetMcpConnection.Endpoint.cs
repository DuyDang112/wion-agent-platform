using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using WionAgent.ControlPlane.Resources.Infrastructure;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class SetMcpConnectionEndpoint : IResourceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPut(RouteConsts.Mcp + "/connections/{id:guid}", Handle)
            .WithTags("Project MCP registry")
            .RequireAuthorization("project-admin");
    }

    private static async Task<IResult> Handle(
        [FromRoute] Guid id,
        [FromBody] SetMcpConnection request,
        IValidator<SetMcpConnection> validator,
        ISetMcpConnectionHandler handler,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ResourceHttp.Invalid();
        }

        var actor = user.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(id, request, actor, cancellationToken);
        return ResourceHttp.Map(result);
    }
}
