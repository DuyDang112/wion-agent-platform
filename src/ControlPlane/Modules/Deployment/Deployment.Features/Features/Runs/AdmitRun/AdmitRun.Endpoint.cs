using FluentValidation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed class AdmitRunEndpoint : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder routes) => routes.MapGroup(RouteConsts.Runs)
        .WithTags("Runs")
        .MapPost("/", Handle)
        .RequireAuthorization("operate")
        .Produces<RunAccepted>(202)
        .ProducesProblem(409);

    private static async Task<IResult> Handle(
        [FromBody] AdmitRunRequest request,
        IValidator<AdmitRunRequest> validator,
        IAdmitRunHandler handler,
        HttpContext http,
        CancellationToken cancellationToken)
    {
        if (!(await validator.ValidateAsync(request, cancellationToken)).IsValid)
        {
            return DeploymentHttp.Invalid();
        }

        var route = http.Request.RouteValues;
        var prefix = route.ContainsKey("org") ? $"/v1/organizations/{route["org"]}/projects/{route["project"]}" : "/v1";
        var result = await handler.HandleAsync(request, prefix, cancellationToken);
        return DeploymentHttp.From(result, accepted => Results.Accepted(accepted.StatusUrl, accepted));
    }
}
