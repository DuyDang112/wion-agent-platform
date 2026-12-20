using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Stable reservation ID per actual provider invocation; unknown charge remains reserved.</summary>
public sealed record RunBudgetReservation(ProjectScope Scope, Guid RunId, Guid CallId, Guid BudgetAccountId, decimal MaxCostUsd, Guid PriceVersionId, Guid? ExperimentId);
