using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Api.Security;

namespace WionAgent.ControlPlane.Api;

public sealed record AuditEntry(Guid Id, string Actor, string Action, Guid TargetId, long? Revision, DateTimeOffset CreatedAt);
internal static class AuditEndpoints
{
    internal static void Map(RouteGroupBuilder v1)
    {
        v1.MapGet("/audit", async (int? offset, int? limit, ControlDatabase db, CancellationToken ct) =>
        {
            if (offset is < 0 or > 10000 || limit is < 1 or > 100) return ApiResults.Invalid();
            var rows = await db.ReadAsync((ctx, token) => ctx.Scoped<AuditRow>().OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id)
                .Skip(offset ?? 0).Take(limit ?? 50).Select(r => new AuditEntry(r.Id, r.Actor, r.Action, r.TargetId, r.Revision, r.CreatedAt))
                .ToListAsync(token), ct);
            return Results.Ok(rows);
        }).WithTags("Audit").RequireAuthorization(Access.Read).Produces<AuditEntry[]>();
    }
}
