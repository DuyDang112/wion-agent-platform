using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.ControlPlane.Resources.Infrastructure;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Infrastructure;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IRegisterModelVersionHandler : IHandler
{
    Task<Result<RegisteredModelVersion>> HandleAsync(
        RegisterModelVersion request,
        string actor,
        CancellationToken cancellationToken);
}

internal sealed class RegisterModelVersionHandler(ResourcesDbContext context) : IRegisterModelVersionHandler
{
    public async Task<Result<RegisteredModelVersion>> HandleAsync(
        RegisterModelVersion request,
        string actor,
        CancellationToken cancellationToken)
    {
        var built = ModelRegistry.Build(
            request.Provider,
            request.InputUsdPerToken,
            request.OutputUsdPerToken,
            request.CachedInputUsdPerToken,
            request.ModelName);
        if (built is not { } model)
        {
            return Result<RegisteredModelVersion>.Failure(ResourceErrors.Invalid);
        }

        var modelJson = PublishedCatalog.Encode(model.Model);
        var priceJson = PublishedCatalog.Encode(model.Price);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.LockModelAsync(transaction, model.Id, cancellationToken);
        context.Set<PlatformModelCatalogRow>().Add(new PlatformModelCatalogRow
        {
            ModelVersion = model.Id,
            PriceVersion = model.Price.PriceVersionId,
            ModelJson = modelJson,
            PriceJson = priceJson,
            ModelDigest = PublishedCatalog.Digest(modelJson),
            PriceDigest = PublishedCatalog.Digest(priceJson),
            Enabled = true,
            Revision = 1
        });
        context.Set<PlatformModelAuditRow>().Add(new PlatformModelAuditRow
        {
            Actor = actor,
            Action = "registered",
            ModelVersion = model.Id,
            Revision = 1
        });

        var committed = await context.CommitResourceAsync(
            transaction, cancellationToken, "platform_model_catalog_pkey",
            "platform_model_catalog_model_version_price_version_key");
        return committed.IsSuccess
            ? Result<RegisteredModelVersion>.Success(new(model.Id, model.Model, model.Price, true, 1))
            : Result<RegisteredModelVersion>.Failure(committed.Error!);
    }
}
