using System.Text.Json;
using Npgsql;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Api;

public sealed record PlatformModelAudit(long Id, string Actor, string Action, Guid ModelVersionId, long Revision, DateTimeOffset CreatedAt);

internal sealed class PlatformModelCatalog(ControlConnectionPool pool)
{
    internal async Task<IResult> ListAsync(int? offset, int? limit, CancellationToken ct)
    {
        if (!DirectorySql.ValidPage(offset, limit)) return ApiResults.Invalid();
        await using var c = await pool.OpenAsync(Guid.Empty, Guid.Empty, ct);
        await using var cmd = DirectorySql.Command(c, null, """
            SELECT model_version,model_json,price_json,enabled,revision
            FROM execution.platform_model_catalog ORDER BY model_version OFFSET @offset LIMIT @limit
            """, ("offset", offset ?? 0), ("limit", limit ?? 50));
        return Results.Ok(await ReadRowsAsync(cmd, ct));
    }

    internal async Task<IResult> AuditListAsync(int? offset, int? limit, CancellationToken ct)
    {
        if (!DirectorySql.ValidPage(offset, limit)) return ApiResults.Invalid();
        await using var c = await pool.OpenAsync(Guid.Empty, Guid.Empty, ct);
        await using var cmd = DirectorySql.Command(c, null, """
            SELECT id,actor,action,model_version,revision,created_at
            FROM control.platform_model_audit ORDER BY id DESC OFFSET @offset LIMIT @limit
            """, ("offset", offset ?? 0), ("limit", limit ?? 50));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        List<PlatformModelAudit> result = [];
        while (await r.ReadAsync(ct))
            result.Add(new(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetGuid(3), r.GetInt64(4), r.GetFieldValue<DateTimeOffset>(5)));
        return Results.Ok(result);
    }

    internal async Task<IResult> RegisterAsync(RegisterModelVersion request, string actor, CancellationToken ct)
    {
        var built = ModelRegistry.Build(request.Provider, request.InputUsdPerToken, request.OutputUsdPerToken, request.CachedInputUsdPerToken, request.ModelName);
        if (built is not { } value) return ApiResults.Invalid();
        var model = PublishedCatalog.Encode(value.Model);
        var price = PublishedCatalog.Encode(value.Price);
        await using var c = await pool.OpenAsync(Guid.Empty, Guid.Empty, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await ModelRegistry.LockAsync(c, tx, value.Id, exclusive: true, ct);
        var inserted = await DirectorySql.ExecuteAsync(c, tx, """
            INSERT INTO execution.platform_model_catalog(model_version,price_version,model_json,price_json,model_digest,price_digest)
            VALUES(@id,@priceId,@model,@price,@modelHash,@priceHash) ON CONFLICT DO NOTHING
            """, ct, ("id", value.Id), ("priceId", value.Price.PriceVersionId), ("model", model), ("price", price),
            ("modelHash", PublishedCatalog.Digest(model)), ("priceHash", PublishedCatalog.Digest(price)));
        if (inserted != 1) return ApiResults.Conflict();
        await AuditAsync(c, tx, actor, "registered", value.Id, 1, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new RegisteredModelVersion(value.Id, value.Model, value.Price, true, 1));
    }

    internal async Task<IResult> EnableAsync(Guid id, SetModelVersionEnabled request, string actor, CancellationToken ct)
    {
        if (id == Guid.Empty || request.ExpectedRevision is < 1 or long.MaxValue) return ApiResults.Invalid();
        await using var c = await pool.OpenAsync(Guid.Empty, Guid.Empty, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        await ModelRegistry.LockAsync(c, tx, id, exclusive: true, ct);
        var changed = await DirectorySql.ExecuteAsync(c, tx, """
            UPDATE execution.platform_model_catalog SET enabled=@enabled,revision=revision+1
            WHERE model_version=@id AND revision=@revision
            """, ct, ("id", id), ("enabled", request.Enabled), ("revision", request.ExpectedRevision));
        if (changed != 1) return ApiResults.Conflict();
        await AuditAsync(c, tx, actor, request.Enabled ? "enabled" : "disabled", id, request.ExpectedRevision + 1, ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    private static Task<int> AuditAsync(NpgsqlConnection c, NpgsqlTransaction tx, string actor, string action, Guid id, long revision, CancellationToken ct) =>
        DirectorySql.ExecuteAsync(c, tx, """
            INSERT INTO control.platform_model_audit(actor,action,model_version,revision) VALUES(@actor,@action,@id,@revision)
            """, ct, ("actor", actor), ("action", action), ("id", id), ("revision", revision));

    internal static async Task<List<RegisteredModelVersion>> ReadRowsAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        await using var r = await cmd.ExecuteReaderAsync(ct);
        List<RegisteredModelVersion> rows = [];
        while (await r.ReadAsync(ct))
            rows.Add(new(r.GetGuid(0), JsonSerializer.Deserialize<PublishedModelSpec>(r.GetString(1))!,
                JsonSerializer.Deserialize<ModelCostQuote>(r.GetString(2))!, r.GetBoolean(3), r.GetInt64(4)));
        return rows;
    }
}
