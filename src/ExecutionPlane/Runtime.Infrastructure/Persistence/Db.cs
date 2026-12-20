using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
namespace WionAgent.Runtime.Infrastructure;

internal static class Db
{
    internal static async Task<NpgsqlConnection> OpenAsync(NpgsqlDataSource db, ProjectScope scope, CancellationToken ct)
    {
        var c = await db.OpenConnectionAsync(ct);
        try
        {
            await using var cmd = new NpgsqlCommand("SELECT set_config('wion.org',@org,false), set_config('wion.project',@project,false)", c);
            cmd.Parameters.AddWithValue("org", scope.OrganizationId.ToString());
            cmd.Parameters.AddWithValue("project", scope.ProjectId.ToString());
            await cmd.ExecuteNonQueryAsync(ct);
            return c;
        }
        catch { await c.DisposeAsync(); throw; }
    }
    internal static NpgsqlCommand Command(NpgsqlConnection c, NpgsqlTransaction? tx, ProjectScope scope, Guid run, string sql,
        params (string Name, object Value)[] parameters)
    {
        var cmd = new NpgsqlCommand(sql, c, tx);
        cmd.Parameters.AddWithValue("org", scope.OrganizationId);
        cmd.Parameters.AddWithValue("project", scope.ProjectId);
        cmd.Parameters.AddWithValue("run", run);
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value);
        return cmd;
    }
    internal static NpgsqlCommand Command(NpgsqlConnection c, NpgsqlTransaction? tx, ExecutionScope s, string sql,
        params (string Name, object Value)[] parameters) => Command(c, tx, s.Project, s.RunId, sql, parameters);
}
