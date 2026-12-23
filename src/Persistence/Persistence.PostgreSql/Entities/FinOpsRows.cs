namespace WionAgent.Persistence.PostgreSql.Entities;

public sealed class BudgetAccountsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Account
    {
        get; set;
    }
    public string Kind { get; set; } = null!;
    public decimal LimitUsd
    {
        get; set;
    }
    public decimal ReservedUsd
    {
        get; set;
    }
    public decimal SpentUsd
    {
        get; set;
    }
    public bool Blocked
    {
        get; set;
    }
}

internal sealed class ModelCallsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid RunId
    {
        get; set;
    }
    public Guid CallId
    {
        get; set;
    }
    public Guid InvocationId
    {
        get; set;
    }
    public string Fingerprint { get; set; } = null!;
    public Guid Fence
    {
        get; set;
    }
    public Guid PriceVersion
    {
        get; set;
    }
    public string QuoteJson { get; set; } = null!;
    public string State { get; set; } = null!;
    public string Accounting { get; set; } = null!;
    public decimal ReservedUsd
    {
        get; set;
    }
    public decimal? ActualUsd
    {
        get; set;
    }
    public string? ResultJson
    {
        get; set;
    }
    public string? FailureJson
    {
        get; set;
    }
    public DateTimeOffset CreatedAt
    {
        get; set;
    }
    public DateTimeOffset? FinalizedAt
    {
        get; set;
    }
    public string? ReconciliationEvidence
    {
        get; set;
    }
    public int DispatchAttempt
    {
        get; set;
    }
}

public sealed class MonthlyBudgetsRow
{
    public Guid Org
    {
        get; set;
    }
    public string Kind { get; set; } = null!;
    public Guid Account
    {
        get; set;
    }
    public DateOnly Month
    {
        get; set;
    }
    public decimal? LimitUsd
    {
        get; set;
    }
    public decimal ReservedUsd
    {
        get; set;
    }
    public decimal SpentUsd
    {
        get; set;
    }
    public long Revision
    {
        get; set;
    }
}

internal sealed class UsageLedgerRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid RunId
    {
        get; set;
    }
    public Guid CallId
    {
        get; set;
    }
    public string EventType { get; set; } = null!;
    public decimal ReservedDelta
    {
        get; set;
    }
    public decimal SpentDelta
    {
        get; set;
    }
    public Guid PriceVersion
    {
        get; set;
    }
    public string? Evidence
    {
        get; set;
    }
    public DateTimeOffset CreatedAt
    {
        get; set;
    }
}
