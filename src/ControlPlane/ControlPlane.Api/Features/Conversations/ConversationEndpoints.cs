using WionAgent.ControlPlane.Api.Security;
using Microsoft.EntityFrameworkCore;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Api;

public sealed record ConversationConsentRequest(Guid ConversationId, Guid DeploymentId, bool ConsentAttested);
public sealed record ConversationSummary(Guid ConversationId, Guid DeploymentId, bool Consent, DateTimeOffset ExpiresAt, long Revision);
internal static class ConversationEndpoints
{
    internal static void Map(RouteGroupBuilder v1)
    {
        var g = v1.MapGroup("/conversations").WithTags("Conversation consent").RequireAuthorization(Access.Operate);
        g.MapPost("/", async (ConversationConsentRequest r, ConversationStore store, CancellationToken ct) =>
            r.ConsentAttested ? ApiResults.From(await store.OpenAsync(r.ConversationId, r.DeploymentId, ct)) : ApiResults.Invalid())
            .Produces(204).ProducesProblem(403);
        g.MapGet("/{id:guid}", async (Guid id, ControlDatabase db, CancellationToken ct) =>
        {
            var row = await db.ReadAsync((ctx, token) => ctx.Scoped<ConversationRow>().Where(r => r.ConversationId == id)
                .Select(r => new ConversationSummary(r.ConversationId, r.DeploymentId, r.Consent, r.ExpiresAt, r.Revision))
                .SingleOrDefaultAsync(token), ct);
            return row is null ? ApiResults.Missing() : Results.Ok(row);
        }).Produces<ConversationSummary>();
        g.MapPost("/{id:guid}/revoke", async (Guid id, ConversationStore store, CancellationToken ct) =>
            ApiResults.From(await store.RevokeAsync(id, ct))).Produces(204).ProducesProblem(403);
    }
}
