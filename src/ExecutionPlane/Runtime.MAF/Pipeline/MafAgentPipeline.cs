using Microsoft.Agents.AI;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.MAF;

/// <summary>One composition point for native MAF agent middleware. Keep
/// deterministic guard logic and metered model/tool gateways outside it.</summary>
internal sealed class MafAgentPipeline(
    MafAgentTelemetryMiddleware telemetry,
    MafAgentGuardrailMiddleware guards)
{
    internal AIAgent Apply(
        AIAgent inner, MafInvocationState invocation,
        Func<ArtifactReference?> readCandidateReference)
    {
        return inner.AsBuilder()
            .Use(
                runFunc: (messages, session, options, next, ct) =>
                    telemetry.InvokeAsync(messages, session, options, next, ct),
                runStreamingFunc: (_, _, _, _, _) =>
                    throw invocation.Reject("maf_streaming_disabled", ErrorKind.Forbidden))
            .Use(
                runFunc: (messages, session, options, next, ct) =>
                    guards.InvokeAsync(invocation, readCandidateReference,
                        messages, session, options, next, ct),
                runStreamingFunc: (_, _, _, _, _) =>
                    throw invocation.Reject("maf_streaming_disabled", ErrorKind.Forbidden))
            // TODO: approved tool-enabled profile: add native function
            // middleware for audit/observation. Functions themselves must be
            // pinned adapters calling IToolInvoker; no direct business writes.
            .Build();
    }
}
