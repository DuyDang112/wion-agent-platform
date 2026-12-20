using Npgsql;
using WionAgent.Runtime.Abstractions.Operations;

namespace WionAgent.ControlPlane.Api;

internal static class OperationalEndpoints
{
    internal static void Map(WebApplication app)
    {
        app.MapGet("/readyz", async (NpgsqlDataSource runtime, ControlConnectionPool control, CancellationToken ct) =>
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                await using var c = await runtime.OpenConnectionAsync(timeout.Token);
                await using var r = new NpgsqlCommand("SELECT 1 FROM execution.monthly_budgets LIMIT 0", c);
                await r.ExecuteNonQueryAsync(timeout.Token);
                await using var d = await control.OpenAsync(Guid.Empty, Guid.Empty, timeout.Token);
                await using var q = new NpgsqlCommand("SELECT 1 FROM control.service_accounts LIMIT 0", d);
                await q.ExecuteNonQueryAsync(timeout.Token);
                return Results.Ok(new { status = "ready" });
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException or OperationCanceledException)
            {
                return ApiResults.Error("not_ready", 503);
            }
        }).AllowAnonymous().WithTags("Health");
        if (app.Configuration.GetValue<bool>("WION_METRICS_ENABLED"))
            app.MapGet("/metrics", () => Results.Text(ExecutionTelemetry.Prometheus(), "text/plain; version=0.0.4"))
                .AllowAnonymous().ExcludeFromDescription();
    }
}
