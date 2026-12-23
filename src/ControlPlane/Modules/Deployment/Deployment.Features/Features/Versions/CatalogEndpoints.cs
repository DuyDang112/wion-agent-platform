using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.Persistence.PostgreSql.Reads;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed record PublishedVersionSummary(
    Guid VersionId,
    string Kind,
    string Digest,
    DateTimeOffset PublishedAt);

public sealed record PublishedVersionDetail(
    Guid VersionId,
    string Kind,
    string Digest,
    DateTimeOffset PublishedAt,
    JsonElement Definition);

public sealed class CatalogEndpoints : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder v1)
    {
        var group = v1.MapGroup("/catalog").WithTags("Catalog").RequireAuthorization("read");
        group.MapGet("/versions", async (
            string? kind,
            int? offset,
            int? limit,
            ControlReadDbContext context,
            CancellationToken ct) =>
        {
            if (offset is < 0 or > 10000 || limit is < 1 or > 100)
            {
                return DeploymentHttp.Invalid();
            }

            var rows = await context.Scoped<VersionRow>()
                .Where(r => kind == null || r.Kind == kind)
                .OrderByDescending(r => r.PublishedAt).ThenBy(r => r.VersionId).Skip(offset ?? 0).Take(limit ?? 50)
                .Select(r => new PublishedVersionSummary(r.VersionId, r.Kind, r.Digest, r.PublishedAt)).ToListAsync(ct);
            return Results.Ok(rows);
        }).Produces<PublishedVersionSummary[]>();
        group.MapGet("/versions/{id:guid}", async (Guid id, ControlReadDbContext context, CancellationToken ct) =>
        {
            var row = await context.Scoped<VersionRow>().SingleOrDefaultAsync(r => r.VersionId == id, ct);
            return row is null
                ? DeploymentHttp.Missing()
                : Results.Ok(new PublishedVersionDetail(
                    row.VersionId, row.Kind, row.Digest, row.PublishedAt,
                    JsonSerializer.Deserialize<JsonElement>(row.CanonicalJson)));
        }).Produces<PublishedVersionDetail>();
    }
}
