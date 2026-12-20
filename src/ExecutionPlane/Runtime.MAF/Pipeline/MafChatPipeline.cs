using Microsoft.Extensions.AI;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.MAF;

internal sealed class MafChatPipeline(MafChatGuardrailMiddleware middleware)
{
    /// <summary>Transfers ownership of the caller-created gateway adapter to
    /// the decorated client; dispose the returned chain exactly once.</summary>
    internal IChatClient Wrap(IChatClient gatewayClient, MafInvocationState invocation)
    {
        try
        {
            return new ChatClientBuilder(gatewayClient)
                .Use(
                    getResponseFunc: (messages, options, next, ct) =>
                        middleware.InvokeAsync(invocation, messages, options, next, ct),
                    getStreamingResponseFunc: (_, _, _, _) =>
                        throw invocation.Reject("maf_streaming_disabled", ErrorKind.Forbidden))
                .Build();
        }
        catch
        {
            gatewayClient.Dispose();
            throw;
        }
    }
}
