using WionAgent.ControlPlane.Api.Security;

namespace WionAgent.ControlPlane.Api;

internal static class DraftEndpoints
{
    internal static void Map(RouteGroupBuilder v1)
    {
        var group = v1.MapGroup("/drafts").WithTags("Drafts");
        group.MapGet("/", (string? kind, int? offset, int? limit, DraftQueries q, CancellationToken ct) => q.ListAsync(kind, offset, limit, ct))
            .RequireAuthorization(Access.Read).Produces<DraftSummary[]>();
        group.MapGet("/{id:guid}", (Guid id, DraftQueries q, CancellationToken ct) => q.GetAsync(id, ct))
            .RequireAuthorization(Access.Read).Produces<DraftDetail>().ProducesProblem(404);
        group.MapPut("/workflows", (WorkflowDraftWrite request, SaveDraft handler, HttpContext h, CancellationToken ct) =>
            handler.WorkflowAsync(request, Access.Actor(h.User), ct)).RequireAuthorization(Access.Edit)
            .Produces(201).Produces(200).ProducesProblem(409).ProducesProblem(422);
        group.MapPut("/agents", (AgentDraftWrite request, SaveDraft handler, HttpContext h, CancellationToken ct) =>
            handler.AgentAsync(request, Access.Actor(h.User), ct)).RequireAuthorization(Access.Edit)
            .Produces(201).Produces(200).ProducesProblem(409).ProducesProblem(422);
        group.MapDelete("/{id:guid}", (Guid id, long expectedRevision, SaveDraft handler, HttpContext h, CancellationToken ct) =>
            handler.ArchiveAsync(id, expectedRevision, Access.Actor(h.User), ct)).RequireAuthorization(Access.Edit)
            .Produces(204).ProducesProblem(409);
        group.MapPost("/{id:guid}/validate", (Guid id, RevisionRequest request, PublishWorkflow handler, HttpContext h, CancellationToken ct) =>
            handler.FromDraftAsync(id, request.ExpectedRevision, false, Access.Actor(h.User), ct)).RequireAuthorization(Access.Edit)
            .Produces<CompilationPreview>().ProducesProblem(409).ProducesProblem(422);
        group.MapPost("/{id:guid}/publish", (Guid id, RevisionRequest request, PublishWorkflow handler, HttpContext h, CancellationToken ct) =>
            handler.FromDraftAsync(id, request.ExpectedRevision, true, Access.Actor(h.User), ct)).RequireAuthorization(Access.Publish)
            .Produces<PublicationResult>().ProducesProblem(409).ProducesProblem(422);
    }
}
