using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Graph step envelope; all I/O runs in activities.</summary>
public sealed record StepInvocation(ExecutionScope Scope, string NodeType, Guid? VersionId, ArtifactReference Input, bool SideEffectsDisabled);
