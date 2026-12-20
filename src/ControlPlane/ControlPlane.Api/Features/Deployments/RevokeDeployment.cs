using WionAgent.Runtime.Abstractions.Dynamic;

namespace WionAgent.ControlPlane.Api;

internal sealed class RevokeDeployment(ControlDatabase db)
{
    internal async Task<IResult> ExecuteAsync(Guid id, Guid? document, string actor, CancellationToken ct)
    {
        if (id == Guid.Empty || DynamicExecution.IsProviderProfile(id) || document == Guid.Empty) return ApiResults.Invalid();
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        // Fixed table names only. Never interpolate input identifiers.
        var sql = document.HasValue
            ? "UPDATE execution.knowledge_access SET enabled=false WHERE org=@org AND project=@project AND deployment_id=@id AND document_version=@document AND enabled RETURNING 1"
            : "UPDATE execution.deployment_access SET enabled=false WHERE org=@org AND project=@project AND deployment_id=@id AND enabled RETURNING 1";
        await using var cmd = db.Command(c, tx, sql, ("id", id), ("document", document ?? Guid.Empty));
        if (await cmd.ExecuteScalarAsync(ct) is null)
        {
            var query = document.HasValue
                ? "SELECT EXISTS(SELECT 1 FROM execution.knowledge_access WHERE org=@org AND project=@project AND deployment_id=@id AND document_version=@document AND NOT enabled)"
                : "SELECT EXISTS(SELECT 1 FROM execution.deployment_access WHERE org=@org AND project=@project AND deployment_id=@id AND NOT enabled)";
            await using var check = db.Command(c, tx, query, ("id", id), ("document", document ?? Guid.Empty));
            return (bool?)await check.ExecuteScalarAsync(ct) == true ? Results.NoContent() : ApiResults.Missing();
        }
        await db.AuditAsync(c, tx, actor, document.HasValue ? "knowledge.revoked" : "deployment.revoked", document ?? id, null, ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}
