using Npgsql;

namespace WionAgent.ControlPlane.Api;

internal sealed class ProjectRoles(ControlDatabase db)
{
    internal async Task<IResult> ListAsync(int? offset, int? limit, CancellationToken ct)
    {
        if (!DirectorySql.ValidPage(offset, limit)) return ApiResults.Invalid();
        await using var c = await db.OpenAsync(ct);
        await using var cmd = db.Command(c, null, """
            SELECT id,name,permissions,revision FROM control.project_roles
            WHERE org=@org AND project=@project ORDER BY id OFFSET @offset LIMIT @limit
            """, ("offset", offset ?? 0), ("limit", limit ?? 50));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        List<ProjectRole> rows = [];
        while (await r.ReadAsync(ct)) rows.Add(new(r.GetGuid(0), r.GetString(1), r.GetFieldValue<string[]>(2), r.GetInt64(3)));
        return Results.Ok(rows);
    }

    internal async Task<IResult> ListBindingsAsync(int? offset, int? limit, CancellationToken ct)
    {
        if (!DirectorySql.ValidPage(offset, limit)) return ApiResults.Invalid();
        await using var c = await db.OpenAsync(ct);
        await using var cmd = db.Command(c, null, """
            SELECT subject,role_id FROM control.role_bindings WHERE org=@org AND project=@project
            ORDER BY subject OFFSET @offset LIMIT @limit
            """, ("offset", offset ?? 0), ("limit", limit ?? 50));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        List<RoleBinding> result = [];
        while (await r.ReadAsync(ct)) result.Add(new(r.GetString(0), r.GetGuid(1)));
        return Results.Ok(result);
    }

    internal async Task<IResult> SetAsync(Guid id, SetProjectRole request, string actor, CancellationToken ct)
    {
        if (id == Guid.Empty || !DirectorySql.ValidName(request.Name) || request.ExpectedRevision is < 0 or long.MaxValue ||
            request.Permissions is not { Length: >= 1 and <= 4 } ||
            request.Permissions.Distinct().Count() != request.Permissions.Length ||
            request.Permissions.Any(p => p is not ("read" or "edit" or "publish" or "operate")))
            return ApiResults.Invalid();
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await AdminAsync(c, tx, actor, ct)) return ApiResults.Error("admin_required", 403);
        var sql = request.ExpectedRevision == 0
            ? "INSERT INTO control.project_roles(org,project,id,name,permissions) VALUES(@org,@project,@id,@name,@permissions) ON CONFLICT DO NOTHING"
            : "UPDATE control.project_roles SET name=@name,permissions=@permissions,revision=revision+1 WHERE org=@org AND project=@project AND id=@id AND revision=@revision";
        await using var cmd = db.Command(c, tx, sql, ("id", id), ("name", request.Name), ("permissions", request.Permissions), ("revision", request.ExpectedRevision));
        if (await cmd.ExecuteNonQueryAsync(ct) != 1) return ApiResults.Conflict();
        await db.AuditAsync(c, tx, actor, "role.updated", id, request.ExpectedRevision + 1, ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new ProjectRole(id, request.Name, request.Permissions, request.ExpectedRevision + 1));
    }

    internal async Task<IResult> BindAsync(RoleBinding request, string actor, CancellationToken ct)
    {
        if (request.Subject is not { Length: > 0 and <= 256 } || string.IsNullOrWhiteSpace(request.Subject) ||
            request.Subject.StartsWith("service:", StringComparison.Ordinal) || request.RoleId == Guid.Empty) return ApiResults.Invalid();
        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if (!await AdminAsync(c, tx, actor, ct)) return ApiResults.Error("admin_required", 403);
        if (request.RoleId is { } role && !await ExistsAsync(c, tx, role, ct)) return ApiResults.Missing();
        await using var cmd = db.Command(c, tx, request.RoleId is null
            ? "DELETE FROM control.role_bindings WHERE org=@org AND project=@project AND subject=@subject"
            : """
              INSERT INTO control.role_bindings(org,project,subject,role_id) VALUES(@org,@project,@subject,@role)
              ON CONFLICT(org,project,subject) DO UPDATE SET role_id=EXCLUDED.role_id
              """, ("subject", request.Subject), ("role", request.RoleId ?? Guid.Empty));
        await cmd.ExecuteNonQueryAsync(ct);
        await db.AuditAsync(c, tx, actor, request.RoleId is null ? "role.unbound" : "role.bound", request.RoleId ?? db.Scope.ProjectId, null, ct);
        await tx.CommitAsync(ct);
        return Results.NoContent();
    }

    internal Task<bool> AdminAsync(NpgsqlConnection c, NpgsqlTransaction tx, string actor, CancellationToken ct) =>
        DirectorySql.LockAdminAsync(c, tx, db.Scope.OrganizationId, db.Scope.ProjectId, actor, ct);

    internal async Task<bool> ExistsAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id, CancellationToken ct)
    {
        await using var cmd = db.Command(c, tx, "SELECT 1 FROM control.project_roles WHERE org=@org AND project=@project AND id=@id", ("id", id));
        return await cmd.ExecuteScalarAsync(ct) is not null;
    }
}
