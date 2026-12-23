using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Activity-local gateway for pinned tools and read-only agent functions.</summary>
public interface IToolInvoker
{
    Task<Result<ToolResult>> InvokeTaskAsync(PreparedTask task, CancellationToken ct);

    Task<Result<ToolResult>> InvokeFunctionAsync(
        AgentRequest agent,
        PinnedAgentFunction function,
        CancellationToken ct);
}
