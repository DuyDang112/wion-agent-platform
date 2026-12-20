using Npgsql;

namespace WionAgent.ControlPlane.Api;

internal static class DirectorySql
{
    internal static NpgsqlCommand Command(NpgsqlConnection c, NpgsqlTransaction? tx, string sql, params (string Key, object Value)[] args)
    {
        var cmd = new NpgsqlCommand(sql, c, tx);
        foreach (var (key, value) in args) cmd.Parameters.AddWithValue(key, value);
        return cmd;
    }

    internal static async Task<int> ExecuteAsync(NpgsqlConnection c, NpgsqlTransaction tx, string sql,
        CancellationToken ct, params (string, object)[] args)
    {
        await using var cmd = Command(c, tx, sql, args);
        return await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static async Task<bool> LockAdminAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid org, Guid project, string actor, CancellationToken ct)
    {
        await using (var gate = Command(c, tx, "SELECT org FROM control.organizations WHERE org=@org FOR UPDATE", ("org", org)))
            if (await gate.ExecuteScalarAsync(ct) is null) return false;
        await using var cmd = Command(c, tx, """
            SELECT EXISTS(SELECT 1 FROM control.org_members WHERE org=@org AND subject=@actor AND role='admin')
                OR (@project <> '00000000-0000-0000-0000-000000000000' AND EXISTS(
                    SELECT 1 FROM control.project_members WHERE org=@org AND project=@project AND subject=@actor AND role='admin'))
            """, ("org", org), ("project", project), ("actor", actor));
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    internal static Task<int> AuditAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid org, Guid project,
        string actor, string action, Guid target, CancellationToken ct) =>
        ExecuteAsync(c, tx, "INSERT INTO control.audit(org,project,id,actor,action,target_id) VALUES(@org,@project,@id,@actor,@action,@target)", ct,
            ("org", org), ("project", project), ("id", Guid.NewGuid()), ("actor", actor), ("action", action), ("target", target));

    internal static bool ValidName(string? value) => value is { Length: >= 1 and <= 128 } && !string.IsNullOrWhiteSpace(value);
    internal static bool ValidBudget(decimal value) => value is >= 0 and <= 1_000_000_000m && decimal.Round(value, 8) == value;
    internal static bool ValidPage(int? offset, int? limit) => offset is not (< 0 or > 10000) && limit is not (< 1 or > 100);
}
