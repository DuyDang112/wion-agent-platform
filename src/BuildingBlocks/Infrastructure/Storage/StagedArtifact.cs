using WionAgent.BuildingBlocks.Domain;
namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Pre-admission upload bound to authorized project; expires if not attached to a run.</summary>
public sealed record StagedArtifact(ProjectScope Scope, ArtifactReference Reference, DateTimeOffset ExpiresAt);
