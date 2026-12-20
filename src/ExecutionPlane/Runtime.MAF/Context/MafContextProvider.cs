using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.MAF;

/// <summary>Native MAF context lifecycle. Grounding and run memory are a single authorized
/// snapshot; no SDK state becomes execution authority.</summary>
internal sealed class MafContextProvider(MafInvocationState invocation,
    IAgentContextReader reader, MafGuardrails guardrails) : AIContextProvider(null, null)
{
    protected override async ValueTask<AIContext> ProvideAIContextAsync(
        InvokingContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        invocation.BeginContext();
        var snapshot = invocation.Pin.Profile is null ? AgentContextSnapshot.Empty :
            invocation.Require(await reader.ReadAsync(invocation.Request.Scope, false, cancellationToken));
        invocation.Require(guardrails.ValidateContext(invocation.Pin, snapshot));
        invocation.CompleteContext(snapshot);
        // Separate User-role content; no context-supplied system messages/tools.
        return snapshot.Items.Count == 0 ? new AIContext() :
            new AIContext { Messages = [new ChatMessage(ChatRole.User, snapshot.Encode())] };
    }

    // The native SDK post-run hook is before durable journal acceptance.
    // Memory is READ from completed prior steps, never written here.
    protected override ValueTask StoreAIContextAsync(InvokedContext context,
        CancellationToken cancellationToken = default) => ValueTask.CompletedTask;
}
