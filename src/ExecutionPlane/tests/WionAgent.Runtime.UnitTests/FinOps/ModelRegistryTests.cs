using WionAgent.Runtime.Infrastructure;
using Xunit;

namespace WionAgent.Runtime.UnitTests.FinOps;

public sealed class ModelRegistryTests
{
    [Fact]
    public void IdenticalRateCardIsStableAndDifferentRatesProduceNewPriceAndModelPins()
    {
        var a = ModelRegistry.Build("mock", .000002m, .000004m, 0)!.Value;
        var b = ModelRegistry.Build("mock", .000002m, .000004m, 0)!.Value;
        var changed = ModelRegistry.Build("mock", .000003m, .000004m, 0)!.Value;
        Assert.Equal(a, b);
        Assert.NotEqual(a.Id, changed.Id);
        Assert.NotEqual(a.Price.PriceVersionId, changed.Price.PriceVersionId);
    }

    [Theory]
    [InlineData("anthropic", "claude-example-20260101")]
    [InlineData("local", "local-model:revision-1")]
    [InlineData("openai", "gpt-4.1-mini-2025-04-14")]
    public void SupportedAdaptersProduceExactModelPins(string provider, string model)
    {
        var result = ModelRegistry.Build(provider, .000001m, .000002m, .000001m, model);
        Assert.NotNull(result);
        Assert.Equal(provider, result.Value.Model.Provider);
        Assert.Equal(model, result.Value.Model.Model);
        Assert.Null(ModelRegistry.Build(provider, .000001m, .000002m, .000001m, "https://attacker.invalid/model"));
    }

    [Theory]
    [InlineData("unknown", 0.000001, 0.000001, 0)]
    [InlineData("openai", 0.0, 0.0, 0.0)]
    [InlineData("mock", -0.000001, 0.000001, 0)]
    [InlineData("mock", 0.000001, 0.000001, 0.000002)]
    public void RejectsUnsupportedProviderAndUnsafePrices(string provider, double input, double output, double cached) =>
        Assert.Null(ModelRegistry.Build(provider, (decimal)input, (decimal)output, (decimal)cached));
}
