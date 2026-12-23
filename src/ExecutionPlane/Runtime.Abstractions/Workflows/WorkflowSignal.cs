using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Durable bounded external signal with stable dedupe ID.</summary>
public sealed record WorkflowSignal(Guid CommandId, string Name, string PayloadJson, string PayloadHash);
