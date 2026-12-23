using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IListHttpOperationVersionsHandler : IHandler
{
    Task<Result<HttpOperationVersionsPage>> HandleAsync(
        Guid id,
        Guid version,
        int? offset,
        int? limit,
        CancellationToken cancellationToken);
}

internal sealed class ListHttpOperationVersionsHandler(ResourcesDbContext context) : IListHttpOperationVersionsHandler
{
    public async Task<Result<HttpOperationVersionsPage>> HandleAsync(
        Guid id,
        Guid version,
        int? offset,
        int? limit,
        CancellationToken cancellationToken)
    {
        if (offset is < 0 or > 10_000 || limit is < 1 or > 100)
        {
            return Result<HttpOperationVersionsPage>.Failure(ResourceErrors.Invalid);
        }

        var exists = await context.Set<HttpConnectionVersionsRow>()
            .AsNoTracking()
            .AnyAsync(row => row.ConnectionId == id && row.VersionId == version, cancellationToken);
        if (!exists)
        {
            return Result<HttpOperationVersionsPage>.Failure(HttpPublicationMappingExtensions.MissingVersion);
        }

        var size = limit ?? 50;
        var operations = await context.Set<HttpOperationVersionsRow>()
            .AsNoTracking()
            .Where(row => row.ConnectionVersion == version)
            .OrderBy(row => row.Name)
            .ThenByDescending(row => row.Version)
            .ThenBy(row => row.VersionId)
            .Skip(offset ?? 0)
            .Take(size + 1)
            .Select(row => new HttpOperationVersionMetadata(
                row.VersionId,
                row.Name,
                row.Version,
                row.Digest))
            .ToArrayAsync(cancellationToken);

        return Result<HttpOperationVersionsPage>.Success(new(
            operations[..Math.Min(operations.Length, size)],
            operations.Length > size));
    }
}
