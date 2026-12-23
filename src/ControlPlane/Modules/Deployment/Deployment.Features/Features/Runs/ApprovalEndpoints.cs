using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Infrastructure.Dynamic;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed record ApprovalDecisionRequest(
    Guid CommandId,
    string Decision,
    bool UseUpdate = false);

public sealed class ApprovalEndpoints : IApiEndpoint
{
    public void MapEndpoint(IEndpointRouteBuilder v1)
    {
        var g = v1.MapGroup("/runs/{id:guid}/approvals").WithTags("Approvals");
        g.MapGet("/", async (Guid id, ApprovalCommandStore store, PostgresRunStore runs, CancellationToken ct) =>
            await runs.InspectAsync(id, ct) is null
                ? DeploymentHttp.Missing()
                : Results.Ok(await store.ReadAsync(id, ct)))
            .RequireAuthorization("read").Produces<ApprovalProjection[]>();
        g.MapPost("/{node}/decision", async (
            Guid id, string node, ApprovalDecisionRequest request, ApprovalCommandStore store, CancellationToken ct) =>
                DeploymentHttp.From(await store.DecideAsync(
                    id, node, request.CommandId, request.Decision, ct, request.UseUpdate)))
            .RequireAuthorization("operate").Produces(204).ProducesProblem(409);
    }
}
