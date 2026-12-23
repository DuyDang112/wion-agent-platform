using Microsoft.Extensions.AI;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Models;

namespace WionAgent.Runtime.MAF;

/// <summary>
/// Verifies chat messages against the published instructions and exact admitted input.
/// </summary>
internal static class MafMessageGuard
{
    internal static Result<ChatMessage[]> Validate(
        IEnumerable<ChatMessage> messages,
        ModelPrompt expected)
    {
        // At most three entries are materialized; a third is a protocol violation.
        var batch = messages.Take(3).ToArray();
        if (batch.Length != 2
            || !Matches(batch[0], ChatRole.System, expected.System)
            || !Matches(batch[1], ChatRole.User, expected.User))
        {
            return Result<ChatMessage[]>.Failure(new Error(
                "maf_message_profile_denied",
                "The fully assembled request differs from the strict pinned prompt.",
                ErrorKind.Forbidden));
        }

        return Result<ChatMessage[]>.Success(batch);
    }

    internal static Result<Unit> ValidateAssembled(
        IEnumerable<ChatMessage> messages,
        ModelPrompt expected,
        AgentContextSnapshot snapshot)
    {
        if (snapshot.Items.Count == 0)
        {
            return Validate(messages, expected).IsSuccess ? Result<Unit>.Success(default) : Denied();
        }

        var batch = messages.Take(4).ToArray();
        // SDK may insert the provider's user message before or after task. Both must
        // appear exactly once, no extra roles, tools or hidden content. Normalize the wire.
        return batch.Length == 3 && Matches(batch[0], ChatRole.System, expected.System) &&
            ((Matches(batch[1], ChatRole.User, expected.User) && Matches(batch[2], ChatRole.User, snapshot.Encode())) ||
             (Matches(batch[2], ChatRole.User, expected.User) && Matches(batch[1], ChatRole.User, snapshot.Encode())))
            ? Result<Unit>.Success(default) : Denied();
    }

    private static Result<Unit> Denied() => Result<Unit>.Failure(new Error(
        "maf_context_messages_denied", "The assembled messages differ from the authorized context.", ErrorKind.Forbidden));

    // Native providers may stamp metadata on messages. The final handoff strips
    // metadata by rebuilding the approved pair from ModelPrompt; content must
    // contain exactly one text item, not hidden function/image/custom content.
    private static bool Matches(ChatMessage message, ChatRole role, string text) =>
        message.Role == role && message.Contents.Count == 1
        && message.Contents[0] is TextContent content
        && string.Equals(content.Text, text, StringComparison.Ordinal);

    internal static ChatMessage[] CanonicalMessages(ModelPrompt prompt) =>
        [new(ChatRole.System, prompt.System), new(ChatRole.User, prompt.User)];

    internal static Result<Unit> ValidateOptions(ChatOptions? options, string pinnedModel)
    {
        if (options is null)
            return Result<Unit>.Success(default);

        // Even benign SDK defaults are not forwarded. Routing, limits and
        // serialization are owned by the existing GatewayChatClient + IModelGateway.
        // Explicit attempts to add authority, prompt text, server history or
        // arbitrary vendor options fail closed.
        if (options.Tools is { Count: > 0 }
            || !string.IsNullOrEmpty(options.Instructions)
            || !string.IsNullOrEmpty(options.ConversationId)
            || options.RawRepresentationFactory is not null
            || options.AdditionalProperties is { Count: > 0 }
            || (!string.IsNullOrEmpty(options.ModelId)
                && !string.Equals(options.ModelId, pinnedModel, StringComparison.Ordinal)))
            return Result<Unit>.Failure(new Error(
                "maf_chat_options_denied", "The chat options exceed the pinned profile.", ErrorKind.Forbidden));

        return Result<Unit>.Success(default);
    }
}
