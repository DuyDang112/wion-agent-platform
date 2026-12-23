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
    Func<ProjectScope, TemporalWorkerOptions[]> Options,
    int MaxProjects = 64);

/// <summary>
/// Reconciles each logical pool's assignments using one Temporal client for the host.
/// </summary>
public static class SharedTemporalWorkers
{
    public static async Task RunAsync(
        IHost host,
        params TemporalWorkerGroup[] groups)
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

    private static async Task ReconcileAsync(
        TemporalClient client,
        TemporalWorkerGroup group,
        ILogger logger,
        CancellationToken stop)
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
                    {
                        throw new WorkerTopologyException();
                    }

                    await ReconcileProjectsAsync(client, group, logger, stop, active, projects);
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
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
        finally
        {
            ExecutionTelemetry.ReportWorkerPool(group.Pool, 0, ready: false);
            await Task.WhenAll(active.Values.Select(poller => StopAsync(poller, group.Pool, logger)));
        }
    }

    private static async Task ReconcileProjectsAsync(
        TemporalClient client,
        TemporalWorkerGroup group,
        ILogger logger,
        CancellationToken stop,
        Dictionary<ProjectScope, Poller> active,
        HashSet<ProjectScope> projects)
    {
        var failed = active.Values.Any(poller => !poller.Running);
        var removed = active
            .Where(entry => !projects.Contains(entry.Key) || !entry.Value.Running)
            .Select(entry => entry.Key)
            .ToArray();
        if (removed.Length > 0)
        {
            ExecutionTelemetry.ReportWorkerPool(group.Pool, active.Count - removed.Length, ready: false);
            await Task.WhenAll(removed.Select(project => StopAsync(active[project], group.Pool, logger)));
            foreach (var project in removed)
            {
                active.Remove(project);
            }
        }

        stop.ThrowIfCancellationRequested();
        foreach (var project in projects.Where(project => !active.ContainsKey(project)))
        {
            active.Add(project, StartProject(client, group.Options(project), stop));
        }

        var running = active.Values.Count(poller => poller.Running);
        var ready = !failed && !stop.IsCancellationRequested && running > 0 && running == active.Count;
        ExecutionTelemetry.ReportWorkerPool(group.Pool, running, ready);
    }

    private static async Task StopAsync(
        Poller poller,
        string pool,
        ILogger logger)
    {
        using var cancellation = poller.Stop;
        try
        {
            await cancellation.CancelAsync();
        }
        catch (AggregateException error)
        {
            logger.LogWarning("Poller cancellation for {Pool}: {Type}", pool, error.GetType().Name);
        }

        try
        {
            await poller.Work;
        }
        catch (Exception error)
        {
            logger.LogWarning("Poller ended for {Pool}: {Type}", pool, error.GetType().Name);
        }
    }

    private static Poller StartProject(
        TemporalClient client,
        TemporalWorkerOptions[] options,
        CancellationToken ct)
    {
        var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var queues = options.Select(queue => RunWorkerAsync(client, queue, stop.Token)).ToArray();
        return new(stop, queues, WaitForQueuesAsync(queues, stop));
    }

    private static async Task WaitForQueuesAsync(
        Task[] queues,
        CancellationTokenSource stop)
    {
        await Task.WhenAny(queues);
        try
        {
            await stop.CancelAsync();
        }
        finally
        {
            await Task.WhenAll(queues);
        }
    }

    private static async Task RunWorkerAsync(
        TemporalClient client,
        TemporalWorkerOptions options,
        CancellationToken ct)
    {
        using var worker = new TemporalWorker(client, options);
        try
        {
            await worker.ExecuteAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    private sealed record Poller(
        CancellationTokenSource Stop,
        Task[] Queues,
        Task Work)
    {
        internal bool Running => Queues.All(queue => !queue.IsCompleted);
    }
}
