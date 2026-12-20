using Microsoft.AspNetCore.Diagnostics;
using Npgsql;

namespace WionAgent.ControlPlane.Api;

internal sealed class ApiExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var result = exception switch
        {
            UnauthorizedAccessException => ApiResults.Error("execution_authority_denied", 403),
            NpgsqlException { IsTransient: true } => ApiResults.Error("database_unavailable", 503),
            TimeoutException => ApiResults.Error("dependency_timeout", 503),
            _ => null
        };
        if (result is null) return false;
        await result.ExecuteAsync(context);
        return true;
    }
}
