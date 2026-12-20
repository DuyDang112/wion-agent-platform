using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Atomic release and ledger append with stable source identity.</summary>
public sealed record BudgetSettlement(RunBudgetReservation Reservation, UsageMeasurement Usage, string? ProviderRequestId, string SourceKey);
