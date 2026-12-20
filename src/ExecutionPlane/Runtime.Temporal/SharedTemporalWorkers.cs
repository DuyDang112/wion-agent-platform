using Microsoft.Extensions.DependencyInjection;
using WionAgent.Runtime.Abstractions.Operations;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Temporalio.Client;
using Temporalio.Worker;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Temporal;

/// <summary>All assignments share one host and Temporal client; per-project queues retain existing history identities.</summary>
public static class SharedTemporalWorkers
{
    public static async Task RunAsync(IHost host, Func<CancellationToken, Task<ProjectScope[]>> discover, Func<ProjectScope, TemporalWorkerOptions> options)
    {
        await host.StartAsync();
        var stop = host.Services.GetRequiredService<IHostApplicationLifetime>().ApplicationStopping;
        var logger = host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("SharedTemporalWorkers");
        var active = new Dictionary<ProjectScope, (CancellationTokenSource Stop, Task Task)>();
        try
        {
            var client = await TemporalHost.ConnectAsync();
            while (!stop.IsCancellationRequested)
            {
                try
                {
                    var assignments = (await discover(stop)).ToHashSet();
                    foreach (var project in active.Keys.Where(p => !assignments.Contains(p) || active[p].Task.IsCompleted).ToArray())
                    {
                        var worker = active[project];
                        await worker.Stop.CancelAsync();
                        try { await worker.Task; }
                        catch (Exception ex) when (!stop.IsCancellationRequested) { logger.LogWarning("Project poller ended: {Type}", ex.GetType().Name); }
                        finally { worker.Stop.Dispose(); active.Remove(project); }
                    }
                    foreach (var project in assignments.Where(p => !active.ContainsKey(p)))
                    {
                        var local = CancellationTokenSource.CreateLinkedTokenSource(stop);
                        active.Add(project, (local, RunWorkerAsync(client, options(project), local.Token)));
                    }
                    ExecutionTelemetry.CycleSucceeded(active.Count);
                }
                catch (OperationCanceledException) when (stop.IsCancellationRequested) { break; }
                catch (WorkerTopologyException) { ExecutionTelemetry.CycleFailed(); throw; }
                catch (Exception ex) { ExecutionTelemetry.CycleFailed(); ExecutionTelemetry.Record("assignment_error"); logger.LogWarning("Assignment cycle deferred: {Type}", ex.GetType().Name); }
                await Task.Delay(TimeSpan.FromSeconds(2), stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            foreach (var worker in active.Values) await worker.Stop.CancelAsync();
            try { await Task.WhenAll(active.Values.Select(w => w.Task)); }
            catch (Exception ex) { logger.LogWarning("Poller shutdown: {Type}", ex.GetType().Name); }
            finally { foreach (var worker in active.Values) worker.Stop.Dispose(); }
            await host.StopAsync();
        }
    }

    private static async Task RunWorkerAsync(TemporalClient client, TemporalWorkerOptions options, CancellationToken ct)
    {
        using var worker = new TemporalWorker(client, options);
        Console.WriteLine($"Worker polling {options.TaskQueue}");
        try { await worker.ExecuteAsync(ct); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }
}
