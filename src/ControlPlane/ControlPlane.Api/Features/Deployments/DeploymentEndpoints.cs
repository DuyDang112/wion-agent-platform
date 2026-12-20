using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using WionAgent.ControlPlane.Api.Security;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.ControlPlane.Api;

public sealed record DeploymentSummary(Guid DeploymentId, string Digest, bool Enabled, DateTimeOffset PublishedAt);
public sealed record KnowledgeAccessSummary(Guid DocumentVersion, string Digest, bool Enabled);
public sealed record DeploymentDetail(DeploymentSummary Deployment, JsonElement Manifest);
internal static class DeploymentEndpoints
{
    internal static void Map(RouteGroupBuilder v1)
    {
        var group = v1.MapGroup("/deployments").WithTags("Deployments");
        group.MapGet("/", async (int? offset, int? limit, ControlDatabase db, CancellationToken ct) =>
        {
            if (offset is < 0 or > 10000 || limit is < 1 or > 100) return ApiResults.Invalid();
            var rows = await db.ReadAsync((ctx, token) =>
                (from d in ctx.Scoped<DeploymentRow>()
                 join a in ctx.Scoped<DeploymentAccessRow>() on d.DeploymentId equals a.DeploymentId
                 where d.DeploymentId != DefaultExecutionProfile.Deployment &&
                     d.DeploymentId != DefaultExecutionProfile.RealDeployment
                 orderby d.PublishedAt descending, d.DeploymentId
                 select new DeploymentSummary(d.DeploymentId, d.Digest, a.Enabled, d.PublishedAt))
                 .Skip(offset ?? 0).Take(limit ?? 50).ToListAsync(token), ct);
            return Results.Ok(rows);
        }).RequireAuthorization(Access.Read).Produces<DeploymentSummary[]>();
        group.MapGet("/{id:guid}", async (Guid id, ControlDatabase db, CancellationToken ct) =>
        {
            if (DynamicExecution.IsProviderProfile(id)) return ApiResults.Missing();
            var row = await db.ReadAsync((ctx, token) =>
                (from d in ctx.Scoped<DeploymentRow>()
                 join a in ctx.Scoped<DeploymentAccessRow>() on d.DeploymentId equals a.DeploymentId
                 where d.DeploymentId == id
                 select new { Summary = new DeploymentSummary(d.DeploymentId, d.Digest, a.Enabled, d.PublishedAt), d.CanonicalJson })
                .SingleOrDefaultAsync(token), ct);
            return row is null ? ApiResults.Missing() : Results.Ok(new DeploymentDetail(row.Summary, JsonSerializer.Deserialize<JsonElement>(row.CanonicalJson)));
        }).RequireAuthorization(Access.Read).Produces<DeploymentDetail>();
        group.MapGet("/{id:guid}/knowledge", async (Guid id, ControlDatabase db, CancellationToken ct) =>
        {
            var rows = await db.ReadAsync((ctx, token) => ctx.Scoped<KnowledgeAccessRow>().Where(r => r.DeploymentId == id)
                .OrderBy(r => r.DocumentVersion).Take(100)
                .Select(r => new KnowledgeAccessSummary(r.DocumentVersion, r.Digest, r.Enabled)).ToListAsync(token), ct);
            return Results.Ok(rows);
        }).RequireAuthorization(Access.Read).Produces<KnowledgeAccessSummary[]>();
        group.MapPost("/{id:guid}/revoke", (Guid id, RevokeDeployment command, HttpContext h, CancellationToken ct) =>
            command.ExecuteAsync(id, null, Access.Actor(h.User), ct)).RequireAuthorization(Access.Publish).Produces(204);
        group.MapPost("/{id:guid}/knowledge/{document:guid}/revoke", (Guid id, Guid document, RevokeDeployment command, HttpContext h, CancellationToken ct) =>
            command.ExecuteAsync(id, document, Access.Actor(h.User), ct)).RequireAuthorization(Access.Publish).Produces(204);
    }
}
