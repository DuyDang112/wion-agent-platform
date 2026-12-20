using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Pinned deterministic business rule inputs; no arbitrary scripts.</summary>
public sealed record RuleRequest(ExecutionScope Scope, Guid RuleVersionId, ArtifactReference Input);
