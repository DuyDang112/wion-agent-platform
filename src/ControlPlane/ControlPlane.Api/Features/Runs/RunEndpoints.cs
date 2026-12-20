using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using WionAgent.ControlPlane.Api.Security;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Infrastructure.Dynamic;

namespace WionAgent.ControlPlane.Api;

public sealed record AdmitRunRequest(Guid RunId, Guid DeploymentId, decimal BudgetUsd, JsonElement Input, Guid? ConversationId);
public sealed record CommandRequest(Guid CommandId);
public sealed record RunAccepted(Guid RunId, Guid DeploymentId, string StatusUrl);
public sealed record RunSummary(Guid RunId, Guid DeploymentId, string Status, decimal Limit, decimal Reserved, decimal Spent, long Revision, DateTimeOffset CreatedAt);

internal static class RunEndpoints
{
    internal static void Map(RouteGroupBuilder v1)
    {
        var group = v1.MapGroup("/runs").WithTags("Runs");
        group.MapPost("/", async (AdmitRunRequest request, PostgresRunStore store, HttpContext http, CancellationToken ct) =>
        {
            if (request.Input.ValueKind != JsonValueKind.Object) return ApiResults.Invalid();
            var result = await store.AdmitDynamicAsync(request.RunId, request.DeploymentId, request.BudgetUsd,
                request.Input.GetRawText(), ct, request.ConversationId);
            var prefix = http.Request.RouteValues.ContainsKey("org")
                ? $"/v1/organizations/{http.Request.RouteValues["org"]}/projects/{http.Request.RouteValues["project"]}"
                : "/v1";
            var url = $"{prefix}/runs/{request.RunId}";
            return ApiResults.From(result, _ => Results.Accepted(url, new RunAccepted(request.RunId, request.DeploymentId, url)));
        }).RequireAuthorization(Access.Operate).Produces<RunAccepted>(202).ProducesProblem(409);
        group.MapGet("/", async (int? offset, int? limit, ControlDatabase db, CancellationToken ct) =>
        {
            if (offset is < 0 or > 10000 || limit is < 1 or > 100) return ApiResults.Invalid();
            var rows = await db.ReadAsync((ctx, token) => ctx.Scoped<RunRow>().OrderByDescending(r => r.CreatedAt).ThenBy(r => r.RunId)
                .Skip(offset ?? 0).Take(limit ?? 50).Select(r => new RunSummary(r.RunId, r.DeploymentId, r.Status, r.BudgetLimit,
                r.ReservedUsd, r.SpentUsd, r.Revision, r.CreatedAt)).ToListAsync(token), ct);
            return Results.Ok(rows);
        }).RequireAuthorization(Access.Read).Produces<RunSummary[]>();
        group.MapGet("/{id:guid}", async (Guid id, PostgresRunStore store, CancellationToken ct) =>
            await store.InspectAsync(id, ct) is { } run ? Results.Ok(run) : ApiResults.Missing())
            .RequireAuthorization(Access.Read).Produces<RunSnapshot>().ProducesProblem(404);
        group.MapGet("/{id:guid}/output", async (Guid id, PostgresRunStore store, CancellationToken ct) =>
        {
            var run = await store.InspectAsync(id, ct);
            if (run is null) return ApiResults.Missing();
            if (run.Status != "completed" || run.Result?.Output is not { } artifact) return ApiResults.Conflict();
            var json = await store.ReadAcceptedAsync(id, artifact, ct);
            return json is null ? ApiResults.Missing() : Results.Content(json, "application/json");
        }).RequireAuthorization(Access.Operate).Produces(200, contentType: "application/json");
        group.MapPost("/{id:guid}/cancel", async (Guid id, CommandRequest request, PostgresRunStore store, CancellationToken ct) =>
            ApiResults.From(await store.CancelAsync(id, request.CommandId, ct)))
            .RequireAuthorization(Access.Operate).Produces(204).ProducesProblem(409);
        group.MapGet("/{id:guid}/steps", async (Guid id, StepProjectionReader reader, PostgresRunStore runs, CancellationToken ct) =>
            await runs.InspectAsync(id, ct) is null ? ApiResults.Missing() : Results.Ok(await reader.ReadAsync(id, ct)))
            .RequireAuthorization(Access.Read).Produces<StepProjection[]>();
        group.MapGet("/{id:guid}/tools", async (Guid id, ToolCallProjectionReader reader, PostgresRunStore runs, CancellationToken ct) =>
            await runs.InspectAsync(id, ct) is null ? ApiResults.Missing() : Results.Ok(await reader.ReadAsync(id, ct)))
            .RequireAuthorization(Access.Read).Produces<ToolCallProjection[]>();
    }
}
