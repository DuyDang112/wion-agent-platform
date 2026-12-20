using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Logical ID persists across Continue-As-New; engine execution chain ID may change.</summary>
public sealed record WorkflowHandle(Guid RunId, string WorkflowId, string? TemporalRunId);
