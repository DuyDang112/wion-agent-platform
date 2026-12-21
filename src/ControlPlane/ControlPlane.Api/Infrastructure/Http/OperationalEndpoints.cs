using Npgsql;
using WionAgent.Persistence.PostgreSql;
using WionAgent.Runtime.Abstractions.Operations;

namespace WionAgent.ControlPlane.Api;

internal static class OperationalEndpoints
{
    internal static void Map(WebApplication app)
    {
        app.MapGet("/readyz", async (NpgsqlDataSource runtime, ControlConnectionPool control, CancellationToken ct) =>
        {
            var ready = await Task.WhenAll(PlatformSchema.IsCompatibleAsync(runtime, ct),
                PlatformSchema.IsCompatibleAsync(control.Source, ct));
            return ready.All(result => result)
                ? Results.Ok(new { status = "ready" })
                : ApiResults.Error("not_ready", 503);
        }).AllowAnonymous().WithTags("Health");
        if (app.Configuration.GetValue<bool>("WION_METRICS_ENABLED"))
            app.MapGet("/metrics", () => Results.Text(ExecutionTelemetry.Prometheus(), "text/plain; version=0.0.4"))
                .AllowAnonymous().ExcludeFromDescription();
    }
}
