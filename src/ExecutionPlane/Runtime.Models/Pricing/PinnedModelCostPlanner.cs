using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Models;

public sealed class PinnedModelCostPlanner(IPublishedExecutionReader catalog) : IModelCostPlanner
{
    public async Task<Result<ModelCostQuote>> QuoteAsync(
        ModelRequest request,
        PinnedModelRoute route,
        CancellationToken ct)
    {
        var read = await catalog.ReadAsync(request.Scope.Project, request.Scope.DeploymentId, ct);
        if (!read.IsSuccess)
        {
            return Result<ModelCostQuote>.Failure(read.Error!);
        }

        var pin = read.Value.ForStep(request.Scope.StepKey);
        var matchesRoute = pin.Digest == route.ManifestDigest
            && pin.Manifest.ModelVersionId == request.ModelVersionId
            && pin.Manifest.ModelVersionId == route.ModelVersionId
            && pin.Manifest.PriceVersionId == route.PriceVersionId
            && pin.Model.Provider == route.Provider
            && pin.Model.Model == route.Model
            && request.MaxOutputTokens == pin.Price.MaxOutputTokens;
        return matchesRoute
            ? Result<ModelCostQuote>.Success(pin.Price)
            : RuntimeErrors.Fail<ModelCostQuote>("price_pin_denied", ErrorKind.Forbidden);
    }
}
