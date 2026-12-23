using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class RegisterMcpServerEndpoint : IResourceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPost(RouteConsts.Mcp + "/servers", Handle)
            .WithTags("Project MCP registry")
            .RequireAuthorization("project-admin");
    }

    private static async Task<IResult> Handle(
        [FromBody] RegisterMcpServer request,
        IValidator<RegisterMcpServer> validator,
        IRegisterMcpServerHandler handler,
        ClaimsPrincipal user,
        CancellationToken cancellationToken)
    {
        var validation = await validator.ValidateAsync(request, cancellationToken);
        if (!validation.IsValid)
        {
            return ResourceHttp.Invalid();
        }

        var actor = user.FindFirstValue("sub")!;
        var result = await handler.HandleAsync(request, actor, cancellationToken);
        return ResourceHttp.Map(result);
    }
}
