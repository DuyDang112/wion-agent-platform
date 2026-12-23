using Microsoft.AspNetCore.Http;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

public static class ResultHttp
{
    public static IResult Problem(
        string code,
        int status) => Results.Problem(
        statusCode: status,
        title: code,
        extensions: new Dictionary<string, object?> { ["code"] = code });

    public static IResult Map<T>(
        Result<T> result,
        Func<T, IResult>? success = null)
    {
        if (result.IsSuccess)
        {
            return success is null ? Results.NoContent() : success(result.Value);
        }

        var error = result.Error!;
        return Problem(error.Code, error.Kind switch
        {
            ErrorKind.Forbidden => StatusCodes.Status403Forbidden,
            ErrorKind.NotFound => StatusCodes.Status404NotFound,
            ErrorKind.Conflict or ErrorKind.UnknownOutcome => StatusCodes.Status409Conflict,
            ErrorKind.Validation or ErrorKind.BudgetExceeded => StatusCodes.Status422UnprocessableEntity,
            ErrorKind.Unavailable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status500InternalServerError
        });
    }
}
