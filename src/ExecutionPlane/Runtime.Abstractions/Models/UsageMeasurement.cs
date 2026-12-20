using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Unknown or partial usage is not free; preserve provider request ID elsewhere.</summary>
public sealed record UsageMeasurement(long? InputTokens, long? OutputTokens, long? CachedTokens, bool IsComplete, decimal? CostUsd);
