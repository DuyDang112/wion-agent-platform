using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Immutable default versions seeded by migration 004.</summary>
public static class BuiltInModelCatalog
{
    public static readonly Guid MockVersionId = Guid.Parse("50000000-0000-4000-8000-000000000001");
    public static readonly Guid OpenAiVersionId = Guid.Parse("50000000-0000-4000-8000-000000000002");

    internal static readonly ModelCostQuote MockPrice = new(
        Guid.Parse("60000000-0000-4000-8000-000000000001"), 512, 128, 0.00001m, 0.00002m);

    internal static readonly ModelCostQuote OpenAiPrice = new(
        Guid.Parse("60000000-0000-4000-8000-000000000002"), 400_000, ModelAdapterDefaults.OpenAiOutputTokens,
        0.00000075m, 0.00000450m)
    { CachedInputUsdPerToken = 0.000000075m };

    internal static readonly PublishedModelSpec MockModel = new(
        "mock", ModelAdapterDefaults.MockModelName, MockPrice.MaxOutputTokens, MockPrice.PriceVersionId);

    internal static readonly PublishedModelSpec OpenAiModel = new(
        "openai", ModelAdapterDefaults.OpenAiModelName, OpenAiPrice.MaxOutputTokens, OpenAiPrice.PriceVersionId);
}
