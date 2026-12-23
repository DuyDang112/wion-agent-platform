using WionAgent.BuildingBlocks.Domain;
namespace WionAgent.Runtime.Abstractions;

public static class RuntimeErrors
{
    public static Result<T> Fail<T>(string code, ErrorKind kind = ErrorKind.Validation) =>
        Result<T>.Failure(new Error(code, "Execution rejected or could not complete.", kind));
}
