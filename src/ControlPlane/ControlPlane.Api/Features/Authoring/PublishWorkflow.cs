using Npgsql;
using System.Text.Json;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Workflow.Compiler;

namespace WionAgent.ControlPlane.Api;

internal sealed class PublishWorkflow(ControlDatabase db, AuthoringCompiler compiler)
{
    internal async Task<IResult> ExecuteAsync(AuthoringRequest request, bool publish, string actor, CancellationToken ct)
    {
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        try
        {
            var prepared = await compiler.PrepareAsync(request, c, tx, ct);
            if (!publish) return Results.Ok(AuthoringCompiler.Preview(prepared.Plan));
            var id = await PublishAsync(c, tx, prepared, ct);
            await db.AuditAsync(c, tx, actor, "deployment.published", id, null, ct);
            await tx.CommitAsync(ct);
            return Results.Ok(new PublicationResult(id));
        }
        catch (DefinitionException e) { return ApiResults.DefinitionRejected(e); }
        catch (DraftConflictException) { return ApiResults.Conflict(); }
    }

    internal async Task<IResult> FromDraftAsync(Guid draft, long revision, bool publish, string actor, CancellationToken ct)
    {
        if (revision < 1) return ApiResults.Invalid();
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        try
        {
            await using var cmd = db.Command(c, tx, """
                SELECT body,published_deployment,published_revision FROM control.drafts WHERE org=@org AND project=@project
                AND id=@id AND kind='workflow' AND NOT archived AND revision=@rev FOR UPDATE
                """, ("id", draft), ("rev", revision));
            string raw;
            await using (var r = await cmd.ExecuteReaderAsync(ct))
            {
                if (!await r.ReadAsync(ct)) return ApiResults.Conflict();
                if (publish && !r.IsDBNull(1) && !r.IsDBNull(2) && r.GetInt64(2) == revision)
                    return Results.Ok(new PublicationResult(r.GetGuid(1)));
                raw = r.GetString(0);
            }
            var request = JsonSerializer.Deserialize<AuthoringRequest>(raw, DraftJson.Options)!;
            var prepared = await compiler.PrepareAsync(request, c, tx, ct);
            if (!publish) return Results.Ok(AuthoringCompiler.Preview(prepared.Plan));
            var id = await PublishAsync(c, tx, prepared, ct);
            await using var update = db.Command(c, tx, """
                UPDATE control.drafts SET published_deployment=@deployment,published_revision=@rev
                WHERE org=@org AND project=@project AND id=@id
                """, ("id", draft), ("deployment", id), ("rev", revision));
            await update.ExecuteNonQueryAsync(ct);
            await db.AuditAsync(c, tx, actor, "draft.published", draft, revision, ct);
            await tx.CommitAsync(ct);
            return Results.Ok(new PublicationResult(id));
        }
        catch (DefinitionException e) { return ApiResults.DefinitionRejected(e); }
        catch (DraftConflictException) { return ApiResults.Conflict(); }
    }
    private Task<Guid> PublishAsync(NpgsqlConnection c, NpgsqlTransaction tx, PreparedAuthoring p, CancellationToken ct) =>
        new DefinitionPublisher(db.Source).PublishInTransactionAsync(c, tx, db.Scope, p.Workflow, p.Capabilities, p.Provider, ct, p.ModelVersionId);
}
