using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Abstractions;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IListPlatformModelsHandler : IHandler
{
    Task<Result<RegisteredModelVersion[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken);
}

internal sealed class ListPlatformModelsHandler(ResourcesDbContext context) : IListPlatformModelsHandler
{
    public async Task<Result<RegisteredModelVersion[]>> HandleAsync(
        int? offset,
        int? limit,
        CancellationToken cancellationToken)
    {
        if (offset is < 0 or > 10_000 || limit is < 1 or > 100)
        {
            return Result<RegisteredModelVersion[]>.Failure(ResourceErrors.Invalid);
        }

        var page = await context.Set<PlatformModelCatalogRow>()
            .AsNoTracking()
            .OrderBy(row => row.ModelVersion)
            .Skip(offset ?? 0)
            .Take(limit ?? 50)
            .Select(row => new { row.ModelVersion, row.ModelJson, row.PriceJson, row.Enabled, row.Revision })
            .ToArrayAsync(cancellationToken);

        var models = page.Select(row => new RegisteredModelVersion(
            row.ModelVersion,
            JsonSerializer.Deserialize<PublishedModelSpec>(row.ModelJson)!,
            JsonSerializer.Deserialize<ModelCostQuote>(row.PriceJson)!,
            row.Enabled,
            row.Revision)).ToArray();

        return Result<RegisteredModelVersion[]>.Success(models);
    }
}
