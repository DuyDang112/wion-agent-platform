using System.Text.Json.Serialization;
namespace WionAgent.Runtime.Abstractions;

/// <summary>Immutable standard text rate card and enforceable billable-token caps; USD rounded upward to 8 decimals.</summary>
public sealed record ModelCostQuote(Guid PriceVersionId, long MaxInputTokens, int MaxOutputTokens,
    decimal InputUsdPerToken, decimal OutputUsdPerToken)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? CachedInputUsdPerToken { get; init; }
    public decimal MaximumUsd => Round(MaxInputTokens * InputUsdPerToken + MaxOutputTokens * OutputUsdPerToken);
    public decimal? Actual(UsageMeasurement usage)
    {
        if (!usage.IsComplete || usage.InputTokens is not >= 0 || usage.OutputTokens is not >= 0
            || usage.CachedTokens is not >= 0 || usage.CachedTokens > usage.InputTokens
            || usage.CachedTokens > 0 && CachedInputUsdPerToken is null) return null;
        var cached = usage.CachedTokens.Value;
        return Round((usage.InputTokens.Value - cached) * InputUsdPerToken
            + cached * (CachedInputUsdPerToken ?? InputUsdPerToken)
            + usage.OutputTokens.Value * OutputUsdPerToken);
    }
    public bool ExceedsBounds(UsageMeasurement usage) =>
        usage.InputTokens > MaxInputTokens || usage.OutputTokens > MaxOutputTokens;
    private static decimal Round(decimal value) => decimal.Round(value, 8, MidpointRounding.ToPositiveInfinity);
}
