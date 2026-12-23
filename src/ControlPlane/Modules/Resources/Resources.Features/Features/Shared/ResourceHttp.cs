using Microsoft.AspNetCore.Http;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Resources.Features;

internal static class ResourceHttp
{
    internal static IResult Map<T>(
        Result<T> result,
        Func<T, IResult>? success = null)
    {
        if (result.Error is { Code: "definition_rejected" } definition)
        {
            return Results.Problem(
                title: definition.Code,
                detail: definition.Message,
                statusCode: 422,
                extensions: new Dictionary<string, object?> { ["code"] = definition.Code });
        }

        return result.Error?.Code == "resource_missing_without_problem"
            ? Results.NotFound()
            : ResultHttp.Map(result, success);
    }

    internal static IResult Ok<T>(T value) => Results.Ok(value);

    internal static IResult Invalid() => ResultHttp.Problem("request_invalid", 422);
}
