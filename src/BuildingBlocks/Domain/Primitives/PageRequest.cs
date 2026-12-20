namespace WionAgent.BuildingBlocks.Domain;

/// <summary>Opaque scoped cursor; validate bounds and request filter fingerprint.</summary>
public sealed record PageRequest(int Size, string? Cursor);
