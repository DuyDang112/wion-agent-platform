using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.MAF;

/// <summary>Adapter-local model-agnostic MAF invocation boundary.</summary>
public interface IMafAgentInvoker
{
    /// <summary>Create isolated agent/session with metered model and scoped tools; no raw provider bypass.</summary>
    Task<Result<AgentResult>> InvokeAsync(AgentRequest request, IModelGateway models, IToolInvoker tools, CancellationToken ct);
}
