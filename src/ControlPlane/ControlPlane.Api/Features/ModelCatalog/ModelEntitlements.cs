using System.Text.Json;
using Npgsql;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Api;

public sealed record ModelEntitlement(Guid Id, PublishedModelSpec Model, ModelCostQuote Price,
    bool Enabled, long Revision, bool PlatformEnabled, bool OrganizationEnabled, bool EffectiveEnabled);

internal sealed class ModelEntitlements(ControlConnectionPool pool)
{
    internal async Task<IResult> ListAsync(Guid org, Guid project, int? offset, int? limit, CancellationToken ct)
    {
        if (!DirectorySql.ValidPage(offset, limit)) return ApiResults.Invalid();
        await using var c = await pool.OpenAsync(org, project, ct);
        var sql = project == Guid.Empty ? """
            SELECT m.model_version,m.model_json,m.price_json,COALESCE(o.enabled,false),COALESCE(o.revision,0),m.enabled,COALESCE(o.enabled,false)
            FROM execution.platform_model_catalog m
            LEFT JOIN execution.organization_model_access o ON o.model_version=m.model_version AND o.org=@org
            WHERE true ORDER BY m.model_version OFFSET @offset LIMIT @limit
            """ : """
            SELECT m.model_version,m.model_json,m.price_json,COALESCE(p.enabled,false),COALESCE(p.revision,0),m.enabled,o.enabled
            FROM execution.organization_model_access o
            JOIN execution.platform_model_catalog m USING(model_version)
            LEFT JOIN execution.project_model_access p ON p.org=o.org AND p.model_version=o.model_version AND p.project=@project
            WHERE o.org=@org AND EXISTS (SELECT 1 FROM execution.projects WHERE org=@org AND project=@project AND active) ORDER BY m.model_version OFFSET @offset LIMIT @limit
            """;
        await using var cmd = DirectorySql.Command(c, null, sql, ("org", org), ("project", project), ("offset", offset ?? 0), ("limit", limit ?? 50));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        List<ModelEntitlement> rows = [];
        while (await r.ReadAsync(ct))
            rows.Add(new(r.GetGuid(0), JsonSerializer.Deserialize<PublishedModelSpec>(r.GetString(1))!,
                JsonSerializer.Deserialize<ModelCostQuote>(r.GetString(2))!, r.GetBoolean(3), r.GetInt64(4),
                r.GetBoolean(5), r.GetBoolean(6), r.GetBoolean(3) && r.GetBoolean(5) && r.GetBoolean(6)));
        return Results.Ok(rows);
    }

    internal async Task<IResult> SetAsync(Guid org, Guid project, Guid id, SetModelVersionEnabled request, string actor, CancellationToken ct)
    {
        if (id == Guid.Empty || request.ExpectedRevision is < 0 or long.MaxValue ||
            request.ExpectedRevision == 0 && !request.Enabled) return ApiResults.Invalid();
        await using var c = await pool.OpenAsync(org, project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await DirectorySql.LockAdminAsync(c, tx, org, project, actor, ct)) return ApiResults.Error("admin_required", 403);

        if (project != Guid.Empty)
        {
            await using var exists = DirectorySql.Command(c, tx, "SELECT 1 FROM execution.projects WHERE org=@org AND project=@project AND active", ("org", org), ("project", project));
            if (await exists.ExecuteScalarAsync(ct) is null) return ApiResults.Missing();
        }

        // Existing policy gate -> version gate. Claims/admissions use the same ordering.
        if (project != Guid.Empty)
            await DirectorySql.ExecuteAsync(c, tx, "SELECT pg_advisory_xact_lock(hashtextextended(@org::text || ':' || @project::text,1810))",
                ct, ("org", org), ("project", project));
        await ModelRegistry.LockAsync(c, tx, id, exclusive: true, ct);
        var args = new (string, object)[] { ("org", org), ("project", project), ("id", id), ("enabled", request.Enabled), ("revision", request.ExpectedRevision) };
        if (request.Enabled && !await ParentAllowsAsync(c, tx, project, args, ct))
            return ApiResults.Error("model_parent_denied", 403);

        if (project != Guid.Empty && request.ExpectedRevision == 0)
            if (!await ProjectModelSnapshot.CopyAsync(c, tx, args, ct)) return ApiResults.Conflict();

        var sql = (project == Guid.Empty, request.ExpectedRevision == 0) switch
        {
            (true, true) => "INSERT INTO execution.organization_model_access(org,model_version) VALUES(@org,@id) ON CONFLICT DO NOTHING",
            (true, false) => "UPDATE execution.organization_model_access SET enabled=@enabled,revision=revision+1 WHERE org=@org AND model_version=@id AND revision=@revision",
            (false, true) => """
                INSERT INTO execution.project_model_access(org,project,model_version,price_version)
                SELECT @org,@project,model_version,price_version FROM execution.platform_model_catalog
                WHERE model_version=@id ON CONFLICT DO NOTHING
                """,
            _ => "UPDATE execution.project_model_access SET enabled=@enabled,revision=revision+1 WHERE org=@org AND project=@project AND model_version=@id AND revision=@revision"
        };
        if (await DirectorySql.ExecuteAsync(c, tx, sql, ct, args) != 1) return ApiResults.Conflict();
        await DirectorySql.ExecuteAsync(c, tx, """
            INSERT INTO control.audit(org,project,id,actor,action,target_id,revision)
            VALUES(@org,@project,@audit,@actor,@action,@id,@next)
            """, ct, ("org", org), ("project", project), ("audit", Guid.NewGuid()), ("actor", actor),
            ("action", request.Enabled ? "model.entitled" : "model.revoked"), ("id", id), ("next", request.ExpectedRevision + 1));
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<bool> ParentAllowsAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid project,
        (string, object)[] args, CancellationToken ct)
    {
        var sql = project == Guid.Empty
            ? "SELECT EXISTS(SELECT 1 FROM execution.platform_model_catalog WHERE model_version=@id AND enabled)"
            : """
                SELECT EXISTS(SELECT 1 FROM execution.platform_model_catalog m
                JOIN execution.organization_model_access o USING(model_version)
                WHERE m.model_version=@id AND m.enabled AND o.org=@org AND o.enabled)
                """;
        await using var cmd = DirectorySql.Command(c, tx, sql, args);
        return await cmd.ExecuteScalarAsync(ct) is true;
    }
}
