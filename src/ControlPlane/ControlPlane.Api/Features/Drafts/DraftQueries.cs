using Microsoft.EntityFrameworkCore;
using System.Text.Json;

namespace WionAgent.ControlPlane.Api;

internal sealed class DraftQueries(ControlDatabase db)
{
    internal async Task<IResult> ListAsync(string? kind, int? offset, int? limit, CancellationToken ct)
    {
        if (kind is not (null or "workflow" or "agent") || offset is < 0 or > 10_000 || limit is < 1 or > 100)
            return ApiResults.Invalid();
        var rows = await db.ReadAsync((ctx, token) => ctx.Scoped<DraftRow>()
            .Where(r => !r.Archived && (kind == null || r.Kind == kind))
            .OrderByDescending(r => r.UpdatedAt).ThenBy(r => r.Id).Skip(offset ?? 0).Take(limit ?? 50)
            .Select(r => new DraftSummary(r.Id, r.Kind, r.Name, r.Revision, r.Archived, r.PublishedDeployment, r.PublishedRevision, r.UpdatedAt))
            .ToListAsync(token), ct);
        return Results.Ok(rows);
    }
    internal async Task<IResult> GetAsync(Guid id, CancellationToken ct)
    {
        var row = await db.ReadAsync((ctx, token) => ctx.Scoped<DraftRow>().SingleOrDefaultAsync(r => r.Id == id, token), ct);
        return row is null ? ApiResults.Missing() : Results.Ok(new DraftDetail(DraftJson.Summary(row),
            JsonSerializer.Deserialize<JsonElement>(row.Body)));
    }
}
