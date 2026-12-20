using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Budget decision must include all applicable limits; denial makes no external call.</summary>
public sealed record BudgetReservationResult(Guid CallId, bool Granted, decimal ReservedUsd, string? ErrorCode);
