using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using WionAgent.ControlPlane.Api.Security;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Serialization;

namespace WionAgent.ControlPlane.Api;

public sealed record PublishedVersionSummary(Guid VersionId, string Kind, string Digest, DateTimeOffset PublishedAt);
public sealed record PublishedVersionDetail(Guid VersionId, string Kind, string Digest, DateTimeOffset PublishedAt, JsonElement Definition);

internal static class CatalogEndpoints
{
    internal static void Map(RouteGroupBuilder v1)
    {
        var group = v1.MapGroup("/catalog").WithTags("Catalog").RequireAuthorization(Access.Read);
        group.MapGet("/capabilities", (BusinessCatalog catalog) => Results.Ok(catalog.Capabilities)).Produces<CapabilityDefinition[]>();
        group.MapGet("/workflows", (BusinessCatalog catalog) => Results.Ok(catalog.Workflows)).Produces<WorkflowDefinition[]>();
        group.MapGet("/examples", (ExampleCatalog examples) => Results.Ok(examples.Names)).Produces<string[]>();
        group.MapGet("/examples/{name}", (string name, ExampleCatalog examples) =>
            examples.Get(name) is { } request ? Results.Ok(request) : ApiResults.Missing()).Produces<AuthoringRequest>();

        group.MapGet("/versions", async (string? kind, int? offset, int? limit, ControlDatabase db, CancellationToken ct) =>
        {
            if (offset is < 0 or > 10000 || limit is < 1 or > 100) return ApiResults.Invalid();
            var rows = await db.ReadAsync((ctx, token) => ctx.Scoped<VersionRow>().Where(r => kind == null || r.Kind == kind)
                .OrderByDescending(r => r.PublishedAt).ThenBy(r => r.VersionId).Skip(offset ?? 0).Take(limit ?? 50)
                .Select(r => new PublishedVersionSummary(r.VersionId, r.Kind, r.Digest, r.PublishedAt)).ToListAsync(token), ct);
            return Results.Ok(rows);
        }).Produces<PublishedVersionSummary[]>();
        group.MapGet("/versions/{id:guid}", async (Guid id, ControlDatabase db, CancellationToken ct) =>
        {
            var row = await db.ReadAsync((ctx, token) => ctx.Scoped<VersionRow>().SingleOrDefaultAsync(r => r.VersionId == id, token), ct);
            return row is null ? ApiResults.Missing() : Results.Ok(new PublishedVersionDetail(row.VersionId, row.Kind, row.Digest,
                row.PublishedAt, JsonSerializer.Deserialize<JsonElement>(row.CanonicalJson)));
        }).Produces<PublishedVersionDetail>();
    }
}
