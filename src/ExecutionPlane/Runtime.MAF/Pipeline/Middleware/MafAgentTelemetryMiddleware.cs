using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace WionAgent.Runtime.MAF;

/// <summary>Best-effort telemetry at the agent boundary, not the durable ledger.</summary>
internal sealed class MafAgentTelemetryMiddleware
{
    internal const string InstrumentationName = "WionAgent.Runtime.MAF";
    private static readonly ActivitySource Source = new(InstrumentationName);
    private static readonly Meter Meter = new(InstrumentationName);
    private static readonly Histogram<double> Duration =
        Meter.CreateHistogram<double>("wionagent.maf.agent.duration", "ms");

    internal async Task<AgentResponse> InvokeAsync(
        IEnumerable<ChatMessage> messages, AgentSession? session,
        AgentRunOptions? options, AIAgent next, CancellationToken ct)
    {
        Activity? activity = null;
        // An exporter/listener failure must not suppress an execution or
        // replace its result. Isolate telemetry-only exceptions.
        try { activity = Source.StartActivity("maf.agent.run"); }
        catch (Exception) { /* telemetry is not the durable record */ }
        var started = Stopwatch.GetTimestamp();
        var outcome = "fault";
        try
        {
            var response = await next.RunAsync(messages, session, options, cancellationToken: ct);
            outcome = "returned"; // NOT durably completed/released; policy check still follows.
            return response;
        }
        catch (MafCallRejectedException)
        {
            outcome = "rejected";
            throw;
        }
        catch (OperationCanceledException)
        {
            outcome = "cancelled";
            throw;
        }
        finally
        {
            // Fixed low-cardinality outcomes only. No prompt, response, PII,
            // provider exception text, IDs or artifact contents in metrics.
            try
            {
                activity?.SetTag("wionagent.outcome", outcome);
                if (outcome == "fault")
                    activity?.SetStatus(ActivityStatusCode.Error);
                activity?.Dispose();
            }
            catch (Exception) { /* telemetry listener failure */ }

            try
            {
                Duration.Record(Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    new KeyValuePair<string, object?>("outcome", outcome));
            }
            catch (Exception) { /* telemetry listener failure */ }
        }
    }
}
