using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Validated output artifact and observable evidence, not hidden reasoning.</summary>
public sealed record AgentResult(ArtifactReference Output, IReadOnlyList<ArtifactReference> Evidence, string Status);
