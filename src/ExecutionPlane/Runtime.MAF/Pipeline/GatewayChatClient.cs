using Microsoft.Extensions.AI;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Models;

namespace WionAgent.Runtime.MAF;

/// <summary>Per-invocation MAF adapter. No provider or automatic retry is exposed.</summary>
internal sealed class GatewayChatClient(AgentRequest request, PinnedModelRoute route,
    IModelGateway gateway, IRunJsonArtifacts artifacts, int maxCalls = 1) : IChatClient
{
    private int _entered;
    internal ArtifactReference? Output { get; private set; }

    public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var slot = Interlocked.Increment(ref _entered) - 1;
        if (slot >= maxCalls || options is not null)
            throw Reject("gateway_call_denied");
        var pair = messages.Take(3).ToArray();
        if (pair.Length != 2 || pair[0].Role != ChatRole.System || pair[1].Role != ChatRole.User
            || pair[0].Contents.Count != 1 || pair[1].Contents.Count != 1
            || pair[0].Contents[0] is not TextContent system || pair[1].Contents[0] is not TextContent user)
            throw Reject("gateway_message_denied");
        var json = ChatPayloadCodec.Encode(new(system.Text ?? "", user.Text ?? ""));
        if (!JsonPayload.IsValid(json)) throw Reject("gateway_payload_bound");
        var input = Require(await artifacts.SaveAsync(request.Scope, ExecutionIdentity.ModelInput(request.Scope, slot),
            json, cancellationToken));
        var result = Require(await gateway.InferAsync(new(request.Scope, ExecutionIdentity.Call(request.Scope, slot),
            route.ModelVersionId, request.BudgetAccountId, input, route.MaxOutputTokens) { Slot = slot }, cancellationToken));
        var output = Require(await artifacts.ReadAsync(request.Scope, result.Output, cancellationToken));
        Output = result.Output;
        return new ChatResponse(new ChatMessage(ChatRole.Assistant, output))
        {
            Usage = new UsageDetails
            {
                InputTokenCount = result.Usage.InputTokens,
                OutputTokenCount = result.Usage.OutputTokens
            }
        };
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages,
        ChatOptions? options = null, CancellationToken cancellationToken = default) => throw Reject("gateway_streaming_disabled");
    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType == typeof(ChatClientMetadata)
            ? new ChatClientMetadata(route.Provider, null, route.Model) : null;
    public void Dispose() { }

    private static MafCallRejectedException Reject(string code) =>
        new(new(code, "The strict chat adapter rejected the call.", ErrorKind.Forbidden));
    private static T Require<T>(Result<T> result) => result.IsSuccess ? result.Value : throw new MafCallRejectedException(result.Error!);
}
