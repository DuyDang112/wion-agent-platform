namespace WionAgent.BuildingBlocks.Domain;

/// <summary>Classification for explicit expected failures, mapped by transport later.</summary>
public enum ErrorKind
{
    Validation,
    NotFound,
    Forbidden,
    Conflict,
    BudgetExceeded,
    Unavailable,
    UnknownOutcome
}
