using WionAgent.BuildingBlocks.Infrastructure;
using Microsoft.AspNetCore.Diagnostics;
using Npgsql;

namespace WionAgent.ControlPlane.Host.Http;

internal sealed class ApiExceptionHandler : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext context,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var result = exception switch
        {
            UnauthorizedAccessException => ResultHttp.Problem("execution_authority_denied", 403),
            NpgsqlException { IsTransient: true } => ResultHttp.Problem("database_unavailable", 503),
            TimeoutException => ResultHttp.Problem("dependency_timeout", 503),
            _ => null
        };
        if (result is null)
        {
            return false;
        }

        await result.ExecuteAsync(context);
        return true;
    }
}
