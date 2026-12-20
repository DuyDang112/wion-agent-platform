namespace WionAgent.ControlPlane.Api;

public sealed record SetMembership(string Subject, string? Role);
public sealed record MembershipEntry(string Subject, string Role);

internal sealed class MembershipService(ControlConnectionPool pool)
{
    internal async Task<IResult> ListAsync(Guid org, Guid project, int? offset, int? limit, CancellationToken ct)
    {
        if (!DirectorySql.ValidPage(offset, limit)) return ApiResults.Invalid();
        await using var c = await pool.OpenAsync(org, project, ct);
        var sql = project == Guid.Empty
            ? "SELECT subject,role FROM control.org_members WHERE org=@org ORDER BY subject OFFSET @offset LIMIT @limit"
            : "SELECT subject,role FROM control.project_members WHERE org=@org AND project=@project ORDER BY subject OFFSET @offset LIMIT @limit";
        await using var cmd = DirectorySql.Command(c, null, sql, ("org", org), ("project", project), ("offset", offset ?? 0), ("limit", limit ?? 50));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var rows = new List<MembershipEntry>();
        while (await r.ReadAsync(ct)) rows.Add(new(r.GetString(0), r.GetString(1)));
        return Results.Ok(rows);
    }

    internal async Task<IResult> SetAsync(Guid org, Guid project, SetMembership request, string actor, CancellationToken ct)
    {
        var validRoles = project == Guid.Empty ? new[] { "admin", "member" } : ["admin", "reader", "editor", "publisher", "operator"];
        if (request.Subject is not { Length: > 0 and <= 256 } || string.IsNullOrWhiteSpace(request.Subject) || request.Subject.StartsWith("service:", StringComparison.Ordinal) ||
            (request.Role is not null && !validRoles.Contains(request.Role))) return ApiResults.Invalid();
        await using var c = await pool.OpenAsync(org, project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await DirectorySql.LockAdminAsync(c, tx, org, project, actor, ct)) return ApiResults.Error("admin_required", 403);
        if (project == Guid.Empty && request.Role != "admin")
        {
            await using var check = DirectorySql.Command(c, tx, """
                SELECT EXISTS(SELECT 1 FROM control.org_members WHERE org=@org AND subject<>@subject AND role='admin')
                OR NOT EXISTS(SELECT 1 FROM control.org_members WHERE org=@org AND subject=@subject AND role='admin')
                """, ("org", org), ("subject", request.Subject));
            if (await check.ExecuteScalarAsync(ct) is not true) return ApiResults.Error("last_organization_admin", 409);
        }
        if (project != Guid.Empty)
        {
            await using var check = DirectorySql.Command(c, tx, "SELECT EXISTS(SELECT 1 FROM control.project_directory WHERE org=@org AND project=@project)", ("org", org), ("project", project));
            if (await check.ExecuteScalarAsync(ct) is not true) return ApiResults.Missing();
        }
        var args = new (string, object)[] { ("org", org), ("project", project), ("subject", request.Subject), ("role", request.Role ?? "") };
        string sql = project == Guid.Empty
            ? request.Role is null ? "DELETE FROM control.org_members WHERE org=@org AND subject=@subject"
              : "INSERT INTO control.org_members(org,subject,role) VALUES(@org,@subject,@role) ON CONFLICT(org,subject) DO UPDATE SET role=EXCLUDED.role"
            : request.Role is null ? "DELETE FROM control.project_members WHERE org=@org AND project=@project AND subject=@subject"
              : "INSERT INTO control.project_members(org,project,subject,role) VALUES(@org,@project,@subject,@role) ON CONFLICT(org,project,subject) DO UPDATE SET role=EXCLUDED.role";
        await DirectorySql.ExecuteAsync(c, tx, sql, ct, args);
        await DirectorySql.AuditAsync(c, tx, org, project, actor, request.Role is null ? "membership.revoked" : "membership.granted", project == Guid.Empty ? org : project, ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }
}
