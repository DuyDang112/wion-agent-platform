using WionAgent.ControlPlane.Api.Security;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Api;

public sealed record ModelSettlementRequest(long InputTokens, long OutputTokens, long CachedTokens, string EvidenceId);
public sealed record ToolSettlementRequest(string Outcome, string EvidenceId);
internal static class ReconciliationEndpoints
{
    internal static void Map(RouteGroupBuilder v1)
    {
        var g = v1.MapGroup("/reconciliation").WithTags("Reconciliation").RequireAuthorization(Access.Operate);
        g.MapGet("/models", async (ReconciliationStore store, CancellationToken ct) => Results.Ok(await store.PendingAsync(ct)))
            .Produces<PendingModelCall[]>();
        g.MapGet("/tools", async (ToolCallProjectionReader store, CancellationToken ct) => Results.Ok(await store.ReadAsync(null, ct)))
            .Produces<ToolCallProjection[]>();
        g.MapPost("/runs/{run:guid}/models/{call:guid}", async (Guid run, Guid call, ModelSettlementRequest r, ReconciliationStore store, CancellationToken ct) =>
            ApiResults.From(await store.SettleAsync(run, call, new(r.InputTokens, r.OutputTokens, r.CachedTokens, true, null), r.EvidenceId, ct)))
            .Produces(204).ProducesProblem(409);
        g.MapPost("/runs/{run:guid}/tools/{node}", async (Guid run, string node, ToolSettlementRequest r, ToolReconciliationStore store, CancellationToken ct) =>
            ApiResults.From(await store.RecordAsync(run, node, r.Outcome, r.EvidenceId, ct))).Produces(204).ProducesProblem(409);
    }
}
