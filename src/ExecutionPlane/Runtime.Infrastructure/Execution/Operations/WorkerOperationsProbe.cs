using System.Net;
using System.Text;
using Microsoft.Extensions.Hosting;
using Npgsql;
using WionAgent.Persistence.PostgreSql;
using WionAgent.Runtime.Abstractions.Operations;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Optional internal-only endpoint. Network policy must restrict monitoring ingress.</summary>
internal sealed class WorkerOperationsProbe(NpgsqlDataSource source) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var configured = Environment.GetEnvironmentVariable("WION_WORKER_PROBE_PORT");
        if (string.IsNullOrEmpty(configured)) return;
        if (!int.TryParse(configured, out int port) || port is < 1024 or > 65535)
            throw new InvalidOperationException("Invalid worker probe port.");
        using var server = new HttpListener();
        server.Prefixes.Add($"http://+:{port}/");
        server.Start();
        using var stop = stoppingToken.Register(server.Stop);
        while (!stoppingToken.IsCancellationRequested)
        {
            HttpListenerContext context;
            try { context = await server.GetContextAsync(); }
            catch (HttpListenerException) when (stoppingToken.IsCancellationRequested) { break; }
            try
            {
                string? path = context.Request.HttpMethod == "GET" ? context.Request.Url?.AbsolutePath : null;
                var (status, content) = path switch
                {
                    "/healthz" => (200, "ok\n"),
                    "/readyz" when ExecutionTelemetry.Ready && await PlatformSchema.IsCompatibleAsync(source, stoppingToken) => (200, "ready\n"),
                    "/readyz" => (503, "not ready\n"),
                    "/metrics" => (200, ExecutionTelemetry.Prometheus()),
                    _ => (404, "not found\n")
                };
                context.Response.StatusCode = status;
                context.Response.ContentType = "text/plain; charset=utf-8";
                byte[] body = Encoding.UTF8.GetBytes(content);
                context.Response.ContentLength64 = body.Length;
                using var budget = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                budget.CancelAfter(TimeSpan.FromSeconds(2));
                await context.Response.OutputStream.WriteAsync(body, budget.Token);
            }
            catch (Exception ex) when (ex is IOException or HttpListenerException or OperationCanceledException) { }
            finally { context.Response.Close(); }
        }
    }
}
