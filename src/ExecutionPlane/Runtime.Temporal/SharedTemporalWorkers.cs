using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Temporalio.Client;
using Temporalio.Worker;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions.Operations;

namespace WionAgent.Runtime.Temporal;

public sealed record TemporalWorkerGroup(
    string Pool,
    Func<CancellationToken, Task<ProjectScope[]>> Discover,
    Func<ProjectScope, TemporalWorkerOptions> Options,
    int MaxProjects = 64);

/// <summary>Each logical pool reconciles its assignments using one Temporal client for the host.</summary>
public static class SharedTemporalWorkers
{
    public static async Task RunAsync(IHost host, params TemporalWorkerGroup[] groups)
    {
        ExecutionTelemetry.ConfigureWorkerPools(groups.Select(group => group.Pool));
        await host.StartAsync();
        var stop = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger(nameof(SharedTemporalWorkers));
        try
        {
            var client = await TemporalHost.ConnectAsync();
            await Task.WhenAll(groups.Select(group => ReconcileAsync(client, group, logger, stop)));
        }
        finally
        {
            await host.StopAsync();
        }
    }

    private static async Task ReconcileAsync(TemporalClient client, TemporalWorkerGroup group, ILogger logger, CancellationToken stop)
    {
        var active = new Dictionary<ProjectScope, Poller>();
        try
        {
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    var projects = (await group.Discover(stop)).ToHashSet();
                    if (projects.Count > group.MaxProjects)
                        throw new WorkerTopologyException();

                    var failed = active.Values.Any(poller => poller.Work.IsCompleted);
                    var removed = active.Keys.Where(project => !projects.Contains(project) || active[project].Work.IsCompleted).ToArray();
                    if (removed.Length > 0)
                        ExecutionTelemetry.ReportWorkerPool(group.Pool, active.Count - removed.Length, ready: false);
                    await Task.WhenAll(removed.Select(project => StopAsync(active[project], group.Pool, logger)).ToArray());
                    foreach (var project in removed) active.Remove(project);

                    foreach (var project in projects.Where(project => !active.ContainsKey(project)))
                    {
                        var options = group.Options(project);
                        var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stop);
                        active.Add(project, new(cancellation, RunWorkerAsync(client, options, cancellation.Token)));
                    }

                    var running = active.Values.Count(poller => !poller.Work.IsCompleted);
                    ExecutionTelemetry.ReportWorkerPool(group.Pool, running, !failed && running > 0 && running == active.Count);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception error)
                {
                    ExecutionTelemetry.ReportWorkerPool(group.Pool, 0, ready: false);
                    ExecutionTelemetry.Record("assignment_error");
                    logger.LogWarning("Assignment cycle failed for {Pool}: {Type}", group.Pool, error.GetType().Name);
                    await Task.WhenAll(active.Values.Select(poller => StopAsync(poller, group.Pool, logger)));
                    active.Clear();
                }
                await Task.Delay(TimeSpan.FromSeconds(2), stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            ExecutionTelemetry.ReportWorkerPool(group.Pool, 0, ready: false);
            await Task.WhenAll(active.Values.Select(poller => StopAsync(poller, group.Pool, logger)));
        }
    }

    private static async Task StopAsync(Poller poller, string pool, ILogger logger)
    {
        using var cancellation = poller.Stop;
        try { await cancellation.CancelAsync(); }
        catch (AggregateException error) { logger.LogWarning("Poller cancellation for {Pool}: {Type}", pool, error.GetType().Name); }
        try { await poller.Work; }
        catch (Exception error) { logger.LogWarning("Poller ended for {Pool}: {Type}", pool, error.GetType().Name); }
    }

    private static async Task RunWorkerAsync(TemporalClient client, TemporalWorkerOptions options, CancellationToken ct)
    {
        using var worker = new TemporalWorker(client, options);
        try { await worker.ExecuteAsync(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    private sealed record Poller(CancellationTokenSource Stop, Task Work);
}
