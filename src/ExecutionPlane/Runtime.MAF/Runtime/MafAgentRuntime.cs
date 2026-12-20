using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

// Retain the namespace/imports of the current Runtime.MAF implementation.
namespace WionAgent.Runtime.MAF;

internal sealed class MafAgentRuntime(IMafAgentInvoker invoker, IModelGateway gateway) : IAgentRuntime
{
    public Task<Result<AgentResult>> ExecuteAsync(AgentRequest request, CancellationToken ct) =>
        invoker.InvokeAsync(request, gateway, DisabledMafTools.Instance, ct);
}

internal sealed class DisabledMafTools : IToolInvoker
{
    internal static readonly DisabledMafTools Instance = new();
    private DisabledMafTools() { }

    public Task<Result<ToolResult>> InvokeAsync(ToolRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Result<ToolResult>.Failure(
            new("maf_tools_disabled", "Tools are disabled for this agent profile.", ErrorKind.Forbidden)));
    }
}
