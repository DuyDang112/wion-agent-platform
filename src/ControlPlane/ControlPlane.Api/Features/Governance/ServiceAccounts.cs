using System.Security.Cryptography;
using Npgsql;

namespace WionAgent.ControlPlane.Api;

internal sealed class ServiceAccounts(ControlDatabase db, ProjectRoles roles)
{
    internal async Task<IResult> ListAsync(int? offset, int? limit, CancellationToken ct)
    {
        if (!DirectorySql.ValidPage(offset, limit)) return ApiResults.Invalid();
        await using var c = await db.OpenAsync(ct);
        await using var cmd = db.Command(c, null, """
            SELECT id,name,role_id,revision,enabled,expires_at FROM control.service_accounts
            WHERE org=@org AND project=@project ORDER BY id OFFSET @offset LIMIT @limit
            """, ("offset", offset ?? 0), ("limit", limit ?? 50));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        List<ServiceAccountInfo> rows = [];
        while (await r.ReadAsync(ct)) rows.Add(Read(r));
        return Results.Ok(rows);
    }

    internal async Task<IResult> CreateAsync(CreateServiceAccount request, string actor, CancellationToken ct)
    {
        if (request.Id == Guid.Empty || request.RoleId == Guid.Empty || !DirectorySql.ValidName(request.Name) ||
            request.LifetimeDays is < 1 or > 90) return ApiResults.Invalid();
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await roles.AdminAsync(c, tx, actor, ct)) return ApiResults.Error("admin_required", 403);
        if (!await roles.ExistsAsync(c, tx, request.RoleId, ct)) return ApiResults.Missing();
        var (token, hash) = Issue(request.Id);
        await using var cmd = db.Command(c, tx, """
            INSERT INTO control.service_accounts(org,project,id,name,role_id,token_hash,expires_at)
            VALUES(@org,@project,@id,@name,@role,@hash,clock_timestamp()+make_interval(days=>@days))
            ON CONFLICT DO NOTHING RETURNING id,name,role_id,revision,enabled,expires_at
            """, ("id", request.Id), ("name", request.Name), ("role", request.RoleId), ("hash", hash), ("days", request.LifetimeDays));
        var info = await ReadOneAsync(cmd, ct);
        if (info is null) return ApiResults.Conflict();
        await db.AuditAsync(c, tx, actor, "service_account.created", request.Id, info.Revision, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new IssuedServiceAccount(info, token));
    }

    internal async Task<IResult> ChangeAsync(Guid id, RotateServiceAccount request, bool revoke, string actor, CancellationToken ct)
    {
        if (id == Guid.Empty || request.ExpectedRevision is < 1 or long.MaxValue ||
            !revoke && (request.LifetimeDays is < 1 or > 90)) return ApiResults.Invalid();
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await roles.AdminAsync(c, tx, actor, ct)) return ApiResults.Error("admin_required", 403);
        var (token, hash) = Issue(id);
        await using var cmd = db.Command(c, tx, """
            UPDATE control.service_accounts SET token_hash=@hash,enabled=NOT @revoke,revision=revision+1,
                expires_at=CASE WHEN @revoke THEN clock_timestamp() ELSE clock_timestamp()+make_interval(days=>@days) END
            WHERE org=@org AND project=@project AND id=@id AND revision=@revision AND enabled
            RETURNING id,name,role_id,revision,enabled,expires_at
            """, ("id", id), ("hash", hash), ("revision", request.ExpectedRevision), ("revoke", revoke), ("days", revoke ? 0 : request.LifetimeDays));
        var info = await ReadOneAsync(cmd, ct);
        if (info is null) return ApiResults.Conflict();
        await db.AuditAsync(c, tx, actor, revoke ? "service_account.revoked" : "service_account.rotated", id, info.Revision, ct);
        await tx.CommitAsync(ct);
        return revoke ? Results.Ok(info) : Results.Ok(new IssuedServiceAccount(info, token));
    }

    private (string Token, byte[] Hash) Issue(Guid id)
    {
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var token = $"wisa.{db.Scope.OrganizationId:N}.{db.Scope.ProjectId:N}.{id:N}.{secret}";
        return (token, Security.LocalCredentials.Hash(token));
    }

    private static async Task<ServiceAccountInfo?> ReadOneAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Read(r) : null;
    }

    private static ServiceAccountInfo Read(NpgsqlDataReader r) =>
        new(r.GetGuid(0), r.GetString(1), r.GetGuid(2), r.GetInt64(3), r.GetBoolean(4), r.GetFieldValue<DateTimeOffset>(5));
}
