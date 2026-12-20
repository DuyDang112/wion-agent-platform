using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Tool permission, schema and mutation gate.</summary>
public interface IToolInvoker
{
    /// <summary>Check live policy and schema, stable action receipt, reconcile uncertainty; reject experiment mutations.</summary>
    Task<Result<ToolResult>> InvokeAsync(ToolRequest request, CancellationToken ct);
}
