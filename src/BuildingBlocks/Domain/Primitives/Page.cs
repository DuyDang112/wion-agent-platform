namespace WionAgent.BuildingBlocks.Domain;

/// <summary>Bounded projection page with freshness information.</summary>
public sealed record Page<T>(IReadOnlyList<T> Items, string? NextCursor, DateTimeOffset AsOf);
