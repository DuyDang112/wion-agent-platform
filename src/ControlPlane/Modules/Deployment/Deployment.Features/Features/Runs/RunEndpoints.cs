using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Infrastructure.Dynamic;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed record AdmitRunRequest(
    Guid RunId,
    Guid DeploymentId,
    decimal BudgetUsd,
    JsonElement Input,
    Guid? ConversationId);

public sealed record CommandRequest(Guid CommandId);

public sealed record RunAccepted(
    Guid RunId,
    Guid DeploymentId,
    string StatusUrl);

public sealed class RunEndpoints : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder v1)
    {
        var group = v1.MapGroup(RouteConsts.Runs).WithTags("Runs");
        group.MapGet("/{id:guid}", async (Guid id, PostgresRunStore store, CancellationToken ct) =>
            await store.InspectAsync(id, ct) is { } run ? Results.Ok(run) : DeploymentHttp.Missing())
            .RequireAuthorization("read").Produces<RunSnapshot>().ProducesProblem(404);
        group.MapGet("/{id:guid}/output", async (Guid id, PostgresRunStore store, CancellationToken ct) =>
        {
            var run = await store.InspectAsync(id, ct);
            if (run is null)
            {
                return DeploymentHttp.Missing();
            }

            if (run.Status != "completed" || run.Result?.Output is not { } artifact)
            {
                return DeploymentHttp.Conflict();
            }

            var json = await store.ReadAcceptedAsync(id, artifact, ct);
            return json is null ? DeploymentHttp.Missing() : Results.Content(json, "application/json");
        }).RequireAuthorization("operate").Produces(200, contentType: "application/json");
        group.MapPost("/{id:guid}/cancel", async (
            Guid id,
            CommandRequest request,
            PostgresRunStore store,
            CancellationToken ct) =>
            DeploymentHttp.From(await store.CancelAsync(id, request.CommandId, ct)))
            .RequireAuthorization("operate").Produces(204).ProducesProblem(409);
        group.MapGet("/{id:guid}/steps", async (
            Guid id,
            StepProjectionReader reader,
            PostgresRunStore runs,
            CancellationToken ct) => await runs.InspectAsync(id, ct) is null
                ? DeploymentHttp.Missing()
                : Results.Ok(await reader.ReadAsync(id, ct)))
            .RequireAuthorization("read").Produces<StepProjection[]>();
        group.MapGet("/{id:guid}/tools", async (
            Guid id,
            ToolCallProjectionReader reader,
            PostgresRunStore runs,
            CancellationToken ct) => await runs.InspectAsync(id, ct) is null
                ? DeploymentHttp.Missing()
                : Results.Ok(await reader.ReadAsync(id, ct)))
            .RequireAuthorization("read").Produces<ToolCallProjection[]>();
    }
}
