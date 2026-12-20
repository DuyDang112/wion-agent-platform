namespace WionAgent.BuildingBlocks.Domain;

/// <summary>Opaque authorized artifact reference; no storage URL or secret.</summary>
public sealed record ArtifactReference(Guid ArtifactId, string Sha256, string MediaType, long SizeBytes);
