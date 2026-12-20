using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Api;

internal static class ApiResults
{
    internal static IResult Error(string code, int status) => Results.Problem(statusCode: status, title: code,
        extensions: new Dictionary<string, object?> { ["code"] = code });
    internal static IResult From<T>(Result<T> result, Func<T, IResult>? success = null)
    {
        if (result.IsSuccess) return success is null ? Results.NoContent() : success(result.Value);
        var error = result.Error!;
        return Error(error.Code, error.Kind switch
        {
            ErrorKind.Forbidden => 403,
            ErrorKind.NotFound => 404,
            ErrorKind.Conflict => 409,
            ErrorKind.Validation => 422,
            ErrorKind.Unavailable => 503,
            ErrorKind.BudgetExceeded => 422,
            ErrorKind.UnknownOutcome => 409,
            _ => 500
        });
    }
    internal static IResult DefinitionRejected(WionAgent.Workflow.Compiler.DefinitionException e) =>
        Results.Problem(title: "definition_rejected", statusCode: 422, detail: e.Message[..Math.Min(512, e.Message.Length)],
            extensions: new Dictionary<string, object?> { ["code"] = "definition_rejected" });
    internal static IResult Missing() => Error("resource_not_found", 404);
    internal static IResult Conflict() => Error("revision_conflict", 409);
    internal static IResult Invalid() => Error("request_invalid", 422);
}
