using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using System.Security.Claims;

namespace WionAgent.ControlPlane.Resources.Features;

public sealed class RegisterModelVersionEndpoint : IPlatformResourceEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes)
    {
        routes.MapPost(RouteConsts.PlatformModels, Handle)
            .WithTags("Platform model catalog")
            .Produces<RegisteredModelVersion>();
    }

    private static async Task<IResult> Handle(
        [FromBody] RegisterModelVersion request,
        IValidator<RegisterModelVersion> validator,
        IRegisterModelVersionHandler handler,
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
        return ResourceHttp.Map(result, ResourceHttp.Ok);
    }
}
