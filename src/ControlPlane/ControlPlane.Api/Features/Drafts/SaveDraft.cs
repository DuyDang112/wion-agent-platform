using System.Text;
using System.Text.Json;
using Npgsql;
using WionAgent.Persistence.PostgreSql.Transactions;
using WionAgent.Workflow.Compiler;

namespace WionAgent.ControlPlane.Api;

internal sealed class SaveDraft(ControlDatabase db, AuthoringCompiler compiler)
{
    internal Task<IResult> WorkflowAsync(WorkflowDraftWrite request, string actor, CancellationToken ct) =>
        SaveAsync(request.Id, request.ExpectedRevision, "workflow", request.Definition?.Workflow?.Name,
            request.Definition, actor, ct);

    internal Task<IResult> TaskAsync(SaveTaskDraft request, string actor, CancellationToken ct) =>
        SaveAsync(request.Id, request.ExpectedRevision, "task", request.Definition.Name, request.Definition, actor, ct);

    internal async Task<IResult> AgentAsync(AgentDraftWrite request, string actor, CancellationToken ct)
    {
        try { await compiler.ValidateAgentAsync(request.Definition, ct); }
        catch (DefinitionException e) { return ApiResults.DefinitionRejected(e); }
        return await SaveAsync(request.Id, request.ExpectedRevision, "agent", request.Definition.Name, request.Definition, actor, ct);
    }

    private async Task<IResult> SaveAsync<T>(Guid id, long expected, string kind, string? name, T body, string actor, CancellationToken ct)
    {
        if (id == Guid.Empty || expected < 0 || expected == long.MaxValue ||
            name is not { Length: >= 1 and <= 128 } || string.IsNullOrWhiteSpace(name) || body is null)
            return ApiResults.Invalid();
        var json = JsonSerializer.Serialize(body, DraftJson.Options);
        if (Encoding.UTF8.GetByteCount(json) > 65_536) return ApiResults.Invalid();
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        // expected=0 is create-only. CAS protects concurrent edits and archive.
        var sql = expected == 0
            ? """
              INSERT INTO control.drafts(org,project,id,kind,name,body) VALUES(@org,@project,@id,@kind,@name,@body)
              ON CONFLICT DO NOTHING RETURNING revision
              """
            : """
              UPDATE control.drafts SET name=@name,body=@body,revision=revision+1,updated_at=clock_timestamp()
              WHERE org=@org AND project=@project AND id=@id AND kind=@kind AND revision=@expected AND NOT archived
              RETURNING revision
              """;
        await using var cmd = db.Command(c, tx, sql, ("id", id), ("kind", kind), ("name", name), ("body", json), ("expected", expected));
        if (await cmd.ExecuteScalarAsync(ct) is not long revision) return ApiResults.Conflict();
        await db.AuditAsync(c, tx, actor, expected == 0 ? "draft.created" : "draft.updated", id, revision, ct);
        await tx.CommitAsync(ct);
        return expected == 0 ? Results.Created($"/v1/organizations/{db.Scope.OrganizationId}/projects/{db.Scope.ProjectId}/drafts/{id}", new { id, revision }) : Results.Ok(new { id, revision });
    }

    internal async Task<IResult> ArchiveAsync(Guid id, long expected, string actor, CancellationToken ct)
    {
        if (expected < 1 || expected == long.MaxValue) return ApiResults.Invalid();
        await using var c = await db.OpenAsync(ct);
        var archived = await PostgresTransactionRunner.RunAsync(c, async (tx, token) =>
        {
            await using var cmd = db.Command(c, tx, """
                UPDATE control.drafts SET archived=true,revision=revision+1,updated_at=clock_timestamp()
                WHERE org=@org AND project=@project AND id=@id AND revision=@expected AND NOT archived RETURNING revision
                """, ("id", id), ("expected", expected));
            if (await cmd.ExecuteScalarAsync(token) is not long revision) return false;
            await db.AuditAsync(c, tx, actor, "draft.archived", id, revision, token);
            return true;
        }, ct);
        return archived ? Results.NoContent() : ApiResults.Conflict();
    }
}
