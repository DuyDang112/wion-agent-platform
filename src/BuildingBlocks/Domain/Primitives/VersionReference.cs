namespace WionAgent.BuildingBlocks.Domain;

/// <summary>Immutable published definition reference scoped by the enclosing ProjectScope.</summary>
public sealed record VersionReference(Guid DefinitionId, Guid VersionId, string Sha256);
