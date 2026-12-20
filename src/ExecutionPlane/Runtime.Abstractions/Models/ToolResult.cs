using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Unknown external state requires reconciliation; no blind retry.</summary>
public sealed record ToolResult(ArtifactReference? Output, ActionState State, string? ExternalReference, string? ErrorCode);
