using WionAgent.BuildingBlocks.Domain;
namespace WionAgent.Runtime.Abstractions;

public interface IModelCostPlanner
{
    /// <summary>Resolve immutable pricing and an enforceable bound for the admitted wire input; no provider call.</summary>
    Task<Result<ModelCostQuote>> QuoteAsync(ModelRequest request, PinnedModelRoute route, CancellationToken ct);
}
