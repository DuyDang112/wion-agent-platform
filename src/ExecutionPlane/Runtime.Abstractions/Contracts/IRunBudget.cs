using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Canonical atomic budget and usage boundary.</summary>
public interface IRunBudget
{
    /// <summary>Atomically check run, project and experiment limits; unique call ID.</summary>
    Task<Result<BudgetReservationResult>> ReserveAsync(RunBudgetReservation request, CancellationToken ct);

    /// <summary>Atomically append immutable usage delta and release known reservation; idempotent source key.</summary>
    Task<Result<Unit>> SettleAsync(BudgetSettlement settlement, CancellationToken ct);

    /// <summary>Retain unresolved liability until provider reconciliation; do not release on timeout.</summary>
    Task<Result<Unit>> MarkUnknownAsync(RunBudgetReservation reservation, string reasonCode, CancellationToken ct);
}
