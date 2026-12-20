namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Transactional claim outcome: New, Replay or Conflict. Response exists only for committed Replay.</summary>
public sealed record IdempotencyClaim(string State, string? ResponseJson);
