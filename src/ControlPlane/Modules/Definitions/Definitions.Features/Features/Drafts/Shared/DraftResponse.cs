using Microsoft.AspNetCore.Http;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.BuildingBlocks.Infrastructure;

namespace WionAgent.ControlPlane.Definitions.Features;

internal static class DraftResponse
{
    internal static IResult Write(
        Result<DraftRevision> result,
        long expectedRevision,
        ProjectScope scope) =>
        Map(result, revision => expectedRevision == 0
            ? Results.Created(
                $"/v1/organizations/{scope.OrganizationId}/projects/{scope.ProjectId}/drafts/{revision.Id}",
                revision)
            : Results.Ok(revision));

    internal static IResult Map<T>(
        Result<T> result,
        Func<T, IResult> success) =>
        result.Error is { Code: "definition_rejected" } error
            ? Results.Problem(
                title: error.Code,
                statusCode: StatusCodes.Status422UnprocessableEntity,
                detail: error.Message,
                extensions: new Dictionary<string, object?> { ["code"] = error.Code })
            : ResultHttp.Map(result, success);
}
