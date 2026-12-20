using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
namespace WionAgent.Runtime.Infrastructure;

public sealed class PinnedModelCostPlanner(PublishedCatalog catalog) : IModelCostPlanner
{
    public async Task<Result<ModelCostQuote>> QuoteAsync(ModelRequest request, PinnedModelRoute route, CancellationToken ct)
    {
        var read = await catalog.ReadAsync(request.Scope.Project, request.Scope.DeploymentId, ct);
        if (!read.IsSuccess) return Result<ModelCostQuote>.Failure(read.Error!);
        var p = read.Value.ForStep(request.Scope.StepKey);
        return p.Digest == route.ManifestDigest && p.Manifest.ModelVersionId == request.ModelVersionId
           && p.Manifest.ModelVersionId == route.ModelVersionId && p.Manifest.PriceVersionId == route.PriceVersionId
           && p.Model.Provider == route.Provider && p.Model.Model == route.Model && request.MaxOutputTokens == p.Price.MaxOutputTokens
            ? Result<ModelCostQuote>.Success(p.Price) : RuntimeErrors.Fail<ModelCostQuote>("price_pin_denied", ErrorKind.Forbidden);
    }
}
