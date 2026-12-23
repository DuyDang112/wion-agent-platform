namespace WionAgent.ControlPlane.Governance.Features;

public sealed record BudgetLimitRequest(
    decimal LimitUsd,
    decimal ExpectedLimitUsd);

public sealed record ProjectBudgetSummary(
    decimal LimitUsd,
    decimal ReservedUsd,
    decimal SpentUsd,
    bool Blocked);

public sealed record MonthlyBudgetLimit(
    DateOnly Month,
    decimal? LimitUsd,
    long ExpectedRevision);

public sealed record MonthlyBudgetSummary(
    DateOnly Month,
    decimal? LimitUsd,
    decimal ReservedUsd,
    decimal SpentUsd,
    long Revision);

public sealed record MonthlyProjectCost(
    Guid ProjectId,
    string Name,
    decimal? LimitUsd,
    decimal ReservedUsd,
    decimal SpentUsd,
    long Revision);

public sealed record UsageLedgerEntry(
    Guid CallId,
    string EventType,
    decimal ReservedDelta,
    decimal SpentDelta,
    Guid PriceVersion,
    DateTimeOffset CreatedAt);
