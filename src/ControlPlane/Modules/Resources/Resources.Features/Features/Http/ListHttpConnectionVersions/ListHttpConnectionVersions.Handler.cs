using Microsoft.EntityFrameworkCore;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Reads;
using WionAgent.Persistence.PostgreSql.Writes;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IListHttpConnectionVersionsHandler : IHandler
{
    Task<Result<HttpConnectionVersionsPage>> HandleAsync(
        Guid id,
        int? offset,
        int? limit,
        CancellationToken cancellationToken);
}

internal sealed class ListHttpConnectionVersionsHandler(
    ResourcesDbContext context) : IListHttpConnectionVersionsHandler
{
    public async Task<Result<HttpConnectionVersionsPage>> HandleAsync(
        Guid id,
        int? offset,
        int? limit,
        CancellationToken cancellationToken)
    {
        if (offset is < 0 or > 10_000 || limit is < 1 or > 100)
        {
            return Result<HttpConnectionVersionsPage>.Failure(ResourceErrors.Invalid);
        }

        var connection = await context.Set<HttpConnectionsRow>()
            .AsNoTracking()
            .Where(row => row.Id == id)
            .Select(row => new
            {
                Summary = new HttpConnectionSummary(
                    row.Id,
                    row.Name,
                    row.Enabled,
                    row.Revision,
                    row.CredentialVersion != null),
                row.CredentialVersion
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (connection is null)
        {
            return Result<HttpConnectionVersionsPage>.Failure(HttpPublicationMappingExtensions.MissingVersion);
        }

        var size = limit ?? 50;
        var versions = await ReadVersionsAsync(id, offset ?? 0, size + 1, cancellationToken);
        return Result<HttpConnectionVersionsPage>.Success(new(
            connection.Summary,
            connection.CredentialVersion,
            versions[..Math.Min(versions.Length, size)],
            versions.Length > size));
    }

    private Task<HttpConnectionVersionMetadata[]> ReadVersionsAsync(
        Guid id,
        int offset,
        int count,
        CancellationToken cancellationToken)
    {
        var query =
            from row in context.Set<HttpConnectionVersionsRow>().AsNoTracking()
            where row.ConnectionId == id
            let json = PostgresJsonText.ToJsonb(row.CanonicalJson)
            let authentication = PostgresJsonText.ToJsonb(PostgresJsonText.ReadProperty(json, "Authentication")!)
            orderby row.Version descending, row.VersionId
            select new HttpConnectionVersionMetadata(
                row.VersionId,
                row.Version,
                row.Digest,
                PostgresJsonText.ReadProperty(json, "Origin")!,
                PostgresJsonText.ReadProperty(authentication, "Type")!);

        return query.Skip(offset).Take(count).ToArrayAsync(cancellationToken);
    }
}
