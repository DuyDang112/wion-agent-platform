using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Curated untrusted retrieval content separated from system instruction.</summary>
public sealed record ContextBundle(ArtifactReference Content, int TokenCount, IReadOnlyList<ArtifactReference> Sources, bool Truncated);
