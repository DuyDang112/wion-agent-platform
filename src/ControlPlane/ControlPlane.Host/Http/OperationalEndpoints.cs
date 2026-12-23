using Npgsql;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.Persistence.PostgreSql.Tenancy;
using WionAgent.ControlPlane.Host.Security;
using WionAgent.Persistence.PostgreSql;
using WionAgent.Runtime.Abstractions.Operations;

namespace WionAgent.ControlPlane.Host.Http;

internal static class OperationalEndpoints
{
    internal static void Map(WebApplication app)
    {
        app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }))
            .AllowAnonymous()
            .WithTags("Health");
        app.MapGet("/readyz", ReadyAsync)
            .AllowAnonymous()
            .WithTags("Health");
        if (app.Configuration.GetValue<bool>("WION_METRICS_ENABLED"))
        {
            app.MapGet("/metrics", () => Results.Text(ExecutionTelemetry.Prometheus(), "text/plain; version=0.0.4"))
                .AllowAnonymous()
                .ExcludeFromDescription();
        }
    }

    private static async Task<IResult> ReadyAsync(
        NpgsqlDataSource runtime,
        ControlDataSource control,
        IdentityDiscoveryReadiness identity,
        CancellationToken cancellationToken)
    {
        var ready = await Task.WhenAll(
            PlatformSchema.IsCompatibleAsync(runtime, cancellationToken),
            PlatformSchema.IsCompatibleAsync(control.Source, cancellationToken),
            identity.IsReadyAsync(cancellationToken));

        return ready.All(result => result)
            ? Results.Ok(new
            {
                status = "ready"
            })
            : ResultHttp.Problem("not_ready", StatusCodes.Status503ServiceUnavailable);
    }
}
