using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.Persistence.PostgreSql.Reads;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed record DeploymentSummary(
    Guid DeploymentId,
    string Digest,
    bool Enabled,
    DateTimeOffset PublishedAt);

public sealed record DeploymentDetail(
    DeploymentSummary Deployment,
    JsonElement Manifest);

public sealed class DeploymentEndpoints : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder v1)
    {
        var group = v1.MapGroup(RouteConsts.Deployments).WithTags("Deployments");
        group.MapGet("/", async (int? offset, int? limit, ControlReadDbContext context, CancellationToken ct) =>
        {
            if (offset is < 0 or > 10000 || limit is < 1 or > 100)
            {
                return DeploymentHttp.Invalid();
            }

            var rows = await (from d in context.Scoped<DeploymentRow>()
                              join a in context.Scoped<DeploymentAccessRow>() on d.DeploymentId equals a.DeploymentId
                              where d.DeploymentId != BootstrapProviderProfiles.MockDeploymentId &&
                                  d.DeploymentId != BootstrapProviderProfiles.OpenAiDeploymentId
                              orderby d.PublishedAt descending, d.DeploymentId
                              select new DeploymentSummary(d.DeploymentId, d.Digest, a.Enabled, d.PublishedAt))
                 .Skip(offset ?? 0).Take(limit ?? 50).ToListAsync(ct);
            return Results.Ok(rows);
        }).RequireAuthorization("read").Produces<DeploymentSummary[]>();
        group.MapGet("/{id:guid}", async (Guid id, ControlReadDbContext context, CancellationToken ct) =>
        {
            if (BootstrapProviderProfiles.IsProfile(id))
            {
                return DeploymentHttp.Missing();
            }

            var row = await (from d in context.Scoped<DeploymentRow>()
                             join a in context.Scoped<DeploymentAccessRow>() on d.DeploymentId equals a.DeploymentId
                             where d.DeploymentId == id
                             select new
                             {
                                 Summary = new DeploymentSummary(d.DeploymentId, d.Digest, a.Enabled, d.PublishedAt),
                                 d.CanonicalJson
                             })
                .SingleOrDefaultAsync(ct);
            return row is null
                ? DeploymentHttp.Missing()
                : Results.Ok(new DeploymentDetail(
                    row.Summary, JsonSerializer.Deserialize<JsonElement>(row.CanonicalJson)));
        }).RequireAuthorization("read").Produces<DeploymentDetail>();
    }
}
