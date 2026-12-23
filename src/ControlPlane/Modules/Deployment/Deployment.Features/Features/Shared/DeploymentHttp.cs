using System.Globalization;
using Microsoft.AspNetCore.Http;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Deployment.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

internal static class DeploymentHttp
{
    internal static PublicationActor Actor(HttpContext http)
    {
        var subject = http.User.FindFirst("sub")!.Value;
        long? revision = http.User.Identity?.AuthenticationType == "ServiceAccount"
            ? long.Parse(http.User.FindFirst("wion_credential_revision")!.Value, CultureInfo.InvariantCulture)
            : null;
        return new PublicationActor(subject, revision);
    }

    internal static IResult From<T>(
        Result<T> result,
        Func<T, IResult>? success = null) => result.Error is { Code: "definition_rejected" } error
        ? Results.Problem(title: error.Code, statusCode: 422, detail: error.Message,
            extensions: new Dictionary<string, object?> { ["code"] = error.Code })
        : ResultHttp.Map(result, success);

    internal static IResult Missing() => ResultHttp.Problem("resource_not_found", 404);

    internal static IResult Conflict() => ResultHttp.Problem("revision_conflict", 409);

    internal static IResult Invalid() => ResultHttp.Problem("request_invalid", 422);
}
