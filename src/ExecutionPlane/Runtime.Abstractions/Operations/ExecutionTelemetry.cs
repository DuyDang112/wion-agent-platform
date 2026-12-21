using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;

namespace WionAgent.Runtime.Abstractions.Operations;

/// <summary>Bounded-cardinality telemetry; never attach tenant IDs, content or secrets.</summary>
public static class ExecutionTelemetry
{
    public const string Name = "WionAgent.Execution";
    public static readonly ActivitySource Traces = new(Name, "1.9");
    private static readonly Meter Meter = new(Name, "1.9");
    private static readonly Counter<long> Events = Meter.CreateCounter<long>("wionagent.operations");
    private static readonly Histogram<double> Duration = Meter.CreateHistogram<double>("wionagent.operation.duration", "s");

    // Fixed label set for dependency-free Prometheus scrape, also emitted as native .NET instruments.
    private static readonly string[] EventNames =
        ["http_ok", "http_rejected", "http_error", "activity_ok", "activity_error", "model_ok", "model_rejected",
         "model_unknown", "model_replay", "budget_denied", "dispatch_ack", "dispatch_retry", "dispatch_dead", "assignment_error"];
    private static readonly long[] Counts = new long[EventNames.Length];
    private static readonly long[] ElapsedTicks = new long[EventNames.Length];
    private static int assignments;
    private static long lastCycle;
    private static System.Collections.Concurrent.ConcurrentDictionary<string, WorkerPool>? workerPools;

    public static void ConfigureWorkerPools(IEnumerable<string> pools)
    {
        var configured = pools.ToDictionary(pool => pool, _ => new WorkerPool(0, 0), StringComparer.Ordinal);
        if (configured.Count == 0 || configured.Keys.Any(pool => pool is not ("agent" or "workflow" or "activity" or "tool")))
            throw new InvalidOperationException("Invalid worker pools.");
        workerPools = new(configured, StringComparer.Ordinal);
    }

    public static void ReportWorkerPool(string pool, int count, bool ready)
    {
        if (workerPools is not { } configured || !configured.ContainsKey(pool))
            throw new InvalidOperationException("Unknown worker pool.");
        configured[pool] = new(count, ready ? Stopwatch.GetTimestamp() : 0);
    }

    public static void Record(string name, long startTimestamp = 0)
    {
        int i = Array.IndexOf(EventNames, name);
        if (i < 0) return;
        Interlocked.Increment(ref Counts[i]);
        Events.Add(1, new KeyValuePair<string, object?>("operation", name));
        if (startTimestamp == 0) return;
        var elapsed = Stopwatch.GetElapsedTime(startTimestamp);
        Interlocked.Add(ref ElapsedTicks[i], elapsed.Ticks);
        Duration.Record(elapsed.TotalSeconds, new KeyValuePair<string, object?>("operation", name));
    }

    public static void CycleSucceeded(int count)
    {
        Volatile.Write(ref assignments, count);
        Interlocked.Exchange(ref lastCycle, Stopwatch.GetTimestamp());
    }

    public static void CycleFailed() => Interlocked.Exchange(ref lastCycle, 0);

    public static bool Ready
    {
        get
        {
            return workerPools is { } configured
                ? configured.Values.All(pool => IsRecent(pool.LastReady))
                : IsRecent(Interlocked.Read(ref lastCycle));
        }
    }

    public static string Prometheus()
    {
        var sb = new System.Text.StringBuilder("# TYPE wionagent_operations_total counter\n");
        for (int i = 0; i < EventNames.Length; i++)
            sb.Append("wionagent_operations_total{operation=\"").Append(EventNames[i]).Append("\"} ")
                .Append(Interlocked.Read(ref Counts[i])).Append('\n');
        sb.Append("# TYPE wionagent_operation_seconds_total counter\n");
        for (int i = 0; i < EventNames.Length; i++)
            sb.Append("wionagent_operation_seconds_total{operation=\"").Append(EventNames[i]).Append("\"} ")
                .Append(TimeSpan.FromTicks(Interlocked.Read(ref ElapsedTicks[i])).TotalSeconds.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
        var pools = workerPools?.ToArray();
        sb.Append("# TYPE wionagent_worker_assignments gauge\nwionagent_worker_assignments ")
            .Append(pools?.Sum(pool => pool.Value.Assignments) ?? Volatile.Read(ref assignments)).Append('\n');
        sb.Append("# TYPE wionagent_worker_ready gauge\nwionagent_worker_ready ").Append(Ready ? 1 : 0).Append('\n');
        if (pools is not null)
        {
            sb.Append("# TYPE wionagent_worker_pool_assignments gauge\n# TYPE wionagent_worker_pool_ready gauge\n");
            foreach (var (name, pool) in pools.OrderBy(pool => pool.Key, StringComparer.Ordinal))
            {
                sb.Append("wionagent_worker_pool_assignments{pool=\"").Append(name).Append("\"} ").Append(pool.Assignments).Append('\n');
                sb.Append("wionagent_worker_pool_ready{pool=\"").Append(name).Append("\"} ").Append(IsRecent(pool.LastReady) ? 1 : 0).Append('\n');
            }
        }
        return sb.ToString();
    }

    private static bool IsRecent(long timestamp) =>
        timestamp != 0 && Stopwatch.GetElapsedTime(timestamp) < TimeSpan.FromSeconds(90);

    private readonly record struct WorkerPool(int Assignments, long LastReady);
}

public sealed class WorkerTopologyException() : Exception("Worker topology or template mismatch.");
