using Microsoft.Extensions.AI;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Models;

namespace WionAgent.Runtime.MAF;

/// <summary>
/// Checks assembled context for each metered call and permits one pinned read-only function.
/// </summary>
internal sealed class MafChatGuardrailMiddleware(
    MafGuardrails guardrails,
    MafFunctionMiddleware functions)
{
    internal async Task<ChatResponse> InvokeAsync(
        MafInvocationState invocation,
        IEnumerable<ChatMessage> messages,
        ChatOptions? options,
        IChatClient next,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        invocation.EnsureNotRejected();
        invocation.Require(MafMessageGuard.ValidateAssembled(messages, invocation.Prompt, invocation.Context));
        invocation.Require(MafMessageGuard.ValidateOptions(options, invocation.Pin.Route.Model));
        try
        {
            var response = await SendAsync(0);
            if (invocation.Pin.Function is null)
            {
                return response;
            }

            // JSON intent bridge keeps the current provider's text-only protocol; execution
            // is native AIFunction, bounded to one exact pinned tool and server-bound input.
            await functions.ExecuteAsync(invocation, response.Text, ct);
            return await SendAsync(1);
        }
        catch (MafCallRejectedException rejected)
        {
            invocation.RememberRejection(rejected.Error);
            throw;
        }

        async Task<ChatResponse> SendAsync(int slot)
        {
            var prompt = ModelPrompt.ForModel(
                invocation.Pin,
                invocation.Prompt.User,
                invocation.Context,
                slot);
            invocation.Require(guardrails.ValidatePrompt(prompt));
            ct.ThrowIfCancellationRequested();
            invocation.BeginGatewayCall(slot);
            var response = await next.GetResponseAsync(
                MafMessageGuard.CanonicalMessages(prompt),
                options: null,
                cancellationToken: ct);
            if (response.Messages.Any(m => m.Contents.Any(c => c is FunctionCallContent or FunctionResultContent)))
            {
                throw invocation.Reject("maf_unadmitted_function_content", ErrorKind.Forbidden);
            }

            return response;
        }
    }
}
