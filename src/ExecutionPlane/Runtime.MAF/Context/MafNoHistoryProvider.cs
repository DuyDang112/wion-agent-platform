using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace WionAgent.Runtime.MAF;

/// <summary>Strict single-invocation history policy: never load old conversation
/// messages or persist new messages through the native history lifecycle.</summary>
internal sealed class MafNoHistoryProvider : ChatHistoryProvider
{
    protected override ValueTask<IEnumerable<ChatMessage>> ProvideChatHistoryAsync(
        InvokingContext context, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult<IEnumerable<ChatMessage>>(Array.Empty<ChatMessage>());
    }

    protected override ValueTask StoreChatHistoryAsync(
        InvokedContext context, CancellationToken cancellationToken = default)
        => ValueTask.CompletedTask;
}
