using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;
using WionAgent.ControlPlane.Resources.Infrastructure;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class CompleteMcpOAuthEndpoint : IResourceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPost(RouteConsts.Mcp + "/oauth/complete", Handle)
            .WithTags("Project MCP registry")
            .RequireAuthorization("project-admin");
    }

    private static async Task<IResult> Handle(
        [FromBody] CompleteMcpOAuth request,
        IValidator<CompleteMcpOAuth> validator,
        ICompleteMcpOAuthHandler handler,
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
