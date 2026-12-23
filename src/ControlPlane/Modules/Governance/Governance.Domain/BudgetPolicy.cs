namespace WionAgent.ControlPlane.Governance.Domain;

public static class BudgetPolicy
{
    public static bool ValidAmount(decimal amount) =>
        amount is >= 0 and <= 1_000_000_000m && decimal.Round(amount, 8) == amount;

    public static bool ValidMonthlyLimit(
        DateOnly month,
        DateOnly today,
        long revision,
        decimal? limit) =>
        month.Day == 1 && month >= today.AddDays(1 - today.Day) && month <= today.AddMonths(24) &&
        GovernanceRules.ValidRevision(revision, create: true) && (limit is null || ValidAmount(limit.Value));

    public static bool CoversUsage(
        decimal? limit,
        decimal spent,
        decimal reserved) => limit is null || spent + reserved <= limit.Value;

    public static DateOnly CurrentMonth(DateOnly today) => today.AddDays(1 - today.Day);
}
