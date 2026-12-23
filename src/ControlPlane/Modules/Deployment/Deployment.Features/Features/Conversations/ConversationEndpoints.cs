using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.Persistence.PostgreSql.Reads;
using Microsoft.EntityFrameworkCore;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed record ConversationConsentRequest(
    Guid ConversationId,
    Guid DeploymentId,
    bool ConsentAttested);

public sealed record ConversationSummary(
    Guid ConversationId,
    Guid DeploymentId,
    bool Consent,
    DateTimeOffset ExpiresAt,
    long Revision);

public sealed class ConversationEndpoints : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder v1)
    {
        var g = v1.MapGroup("/conversations").WithTags("Conversation consent").RequireAuthorization("operate");
        g.MapPost("/", async (ConversationConsentRequest r, ConversationStore store, CancellationToken ct) =>
            r.ConsentAttested
                ? DeploymentHttp.From(await store.OpenAsync(r.ConversationId, r.DeploymentId, ct))
                : DeploymentHttp.Invalid())
            .Produces(204).ProducesProblem(403);
        g.MapGet("/{id:guid}", async (Guid id, ControlReadDbContext context, CancellationToken ct) =>
        {
            var row = await context.Scoped<ConversationRow>()
                .Where(r => r.ConversationId == id)
                .Select(r => new ConversationSummary(
                    r.ConversationId, r.DeploymentId, r.Consent, r.ExpiresAt, r.Revision))
                .SingleOrDefaultAsync(ct);
            return row is null ? DeploymentHttp.Missing() : Results.Ok(row);
        }).Produces<ConversationSummary>();
        g.MapPost("/{id:guid}/revoke", async (Guid id, ConversationStore store, CancellationToken ct) =>
            DeploymentHttp.From(await store.RevokeAsync(id, ct))).Produces(204).ProducesProblem(403);
    }
}
