using WionAgent.Runtime.Abstractions;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.MAF;

/// <summary>Native agent middleware. Validates the authoritative artifact only
/// after MAF returns. A successful AgentResponse never grants release authority.</summary>
internal sealed class MafAgentGuardrailMiddleware(
    IRunJsonArtifacts artifacts,
    MafGuardrails guardrails, IAgentContextReader context)
{
    internal async Task<AgentResponse> InvokeAsync(
        MafInvocationState invocation,
        Func<ArtifactReference?> readCandidateReference,
        IEnumerable<ChatMessage> messages,
        AgentSession? session,
        AgentRunOptions? options,
        AIAgent next,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        invocation.BeginRun();
        var admitted = invocation.Require(MafMessageGuard.Validate(messages, invocation.Prompt));

        // Native context provider resolves Grounding + Memory before the chat
        // layer, and the chat guard checks final messages + one-call boundary.
        var response = await next.RunAsync(admitted, session, options, cancellationToken: ct);

        invocation.EnsureNotRejected();
        ct.ThrowIfCancellationRequested();
        if (readCandidateReference() is not { } output)
            throw invocation.Reject("agent_output_missing", ErrorKind.UnknownOutcome);
        if (output.ArtifactId == invocation.Request.Input.ArtifactId)
            throw invocation.Reject("agent_output_identity_denied", ErrorKind.Forbidden);

        invocation.Require(guardrails.ValidateOutputReference(output));
        var json = invocation.Require(await artifacts.ReadAsync(
            invocation.Request.Scope, output, ct));

        invocation.Require(guardrails.ValidateOutput(output, json, invocation.Pin.Schemas));
        invocation.Require(AgentContentPolicy.ValidateOutput(invocation.Pin.Profile, json));
        if (invocation.Pin.Profile is not null)
        {
            var live = invocation.Require(await context.ReadAsync(invocation.Request.Scope,
                invocation.Pin.Function is not null, ct));
            if (!live.Items.SequenceEqual(invocation.Context.Items))
                throw invocation.Reject("maf_context_changed", ErrorKind.Forbidden);
        }

        ct.ThrowIfCancellationRequested();
        invocation.Accept(output);
        return response; // internal SDK response only; invoker publishes ref, not text.
    }
}
