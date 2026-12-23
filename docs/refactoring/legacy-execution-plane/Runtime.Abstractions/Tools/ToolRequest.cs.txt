using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Stable business intent for write tools; policy enforced before external call.</summary>
public sealed record ToolRequest(ExecutionScope Scope, Guid ToolVersionId, ArtifactReference Input, string? BusinessActionKey, bool SideEffectsDisabled);
