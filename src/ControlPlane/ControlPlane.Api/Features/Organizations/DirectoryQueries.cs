using Npgsql;

namespace WionAgent.ControlPlane.Api;

internal sealed class DirectoryQueries(ControlConnectionPool pool)
{
    internal async Task<IResult> ListAsync(Guid org, string actor, int? offset, int? limit, CancellationToken ct)
    {
        if (!DirectorySql.ValidPage(offset, limit)) return ApiResults.Invalid();
        await using var c = await pool.OpenAsync(org, Guid.Empty, ct);
        var sql = org == Guid.Empty ? "SELECT org,name,created_at FROM control.list_organizations(@actor,@offset,@limit)" : """
            SELECT project,name,created_at FROM control.project_directory p WHERE org=@org AND
              (EXISTS(SELECT 1 FROM control.org_members WHERE org=@org AND subject=@actor AND role='admin')
              OR EXISTS(SELECT 1 FROM control.project_members m WHERE m.org=p.org AND m.project=p.project AND m.subject=@actor) OR control.has_custom_membership(p.org,p.project,@actor))
            ORDER BY project OFFSET @offset LIMIT @limit
            """;
        await using var cmd = DirectorySql.Command(c, null, sql, ("org", org), ("actor", actor), ("offset", offset ?? 0), ("limit", limit ?? 50));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var rows = new List<DirectoryEntry>();
        while (await r.ReadAsync(ct)) rows.Add(new(r.GetGuid(0), r.GetString(1), r.GetFieldValue<DateTimeOffset>(2)));
        return Results.Ok(rows);
    }

    internal async Task<IResult> AuditAsync(Guid org, int? offset, int? limit, CancellationToken ct)
    {
        if (!DirectorySql.ValidPage(offset, limit)) return ApiResults.Invalid();
        await using var c = await pool.OpenAsync(org, Guid.Empty, ct);
        await using var cmd = DirectorySql.Command(c, null, """
            SELECT id,actor,action,target_id,revision,created_at FROM control.audit
            WHERE org=@org AND project='00000000-0000-0000-0000-000000000000'
            ORDER BY created_at DESC,id OFFSET @offset LIMIT @limit
            """, ("org", org), ("offset", offset ?? 0), ("limit", limit ?? 50));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        List<AuditEntry> rows = [];
        while (await r.ReadAsync(ct))
            rows.Add(new(r.GetGuid(0), r.GetString(1), r.GetString(2), r.GetGuid(3),
                r.IsDBNull(4) ? null : r.GetInt64(4), r.GetFieldValue<DateTimeOffset>(5)));
        return Results.Ok(rows);
    }

    internal async Task<IResult> ReadAsync(Guid org, Guid project, CancellationToken ct)
        => await FindAsync(org, project, ct) is { } entry ? Results.Ok(entry) : ApiResults.Missing();

    internal async Task<DirectoryEntry?> FindAsync(Guid org, Guid project, CancellationToken ct)
    {
        await using var c = await pool.OpenAsync(org, project, ct);
        var sql = project == Guid.Empty ? "SELECT org,name,created_at FROM control.organizations WHERE org=@org"
            : "SELECT project,name,created_at FROM control.project_directory WHERE org=@org AND project=@project";
        await using var cmd = DirectorySql.Command(c, null, sql, ("org", org), ("project", project));
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new DirectoryEntry(r.GetGuid(0), r.GetString(1), r.GetFieldValue<DateTimeOffset>(2)) : null;
    }
}
