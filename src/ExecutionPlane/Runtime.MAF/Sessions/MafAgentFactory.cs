using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.MAF;

/// <summary>Framework-native construction, separated from invocation lifecycle.</summary>
internal sealed class MafAgentFactory(
    IAgentContextReader context,
    MafGuardrails guardrails)
{
    internal AIAgent Create(IChatClient guardedClient, MafInvocationState invocation) =>
        new ChatClientAgent(guardedClient, BuildOptions(invocation));

    internal ChatClientAgentOptions BuildOptions(MafInvocationState invocation) => new()
    {
        // The provided IChatClient is ALREADY metered and guarded. Never allow
        // implicit function invocation or model-client decoration to bypass it.
        UseProvidedChatClientAsIs = true,
        AIContextProviders =
        [
            new MafContextProvider(invocation, context, guardrails)
        ],
        ChatHistoryProvider = new MafNoHistoryProvider()

        // Instructions are passed as the exact System message by the invoker,
        // not as ChatOptions.Instructions (keeps the admitted gateway wire shape).
        // No Tools, conversation IDs, raw SDK options, or routing overrides.
    };
}
