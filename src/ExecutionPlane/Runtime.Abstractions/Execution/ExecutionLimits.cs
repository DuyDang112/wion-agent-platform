using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Hard bounds, enforced across child steps and provider calls.</summary>
public sealed record ExecutionLimits(TimeSpan MaxRunDuration, decimal MaxCostUsd, int MaxParallel, int MaxDelegationDepth, int MaxIterations);
