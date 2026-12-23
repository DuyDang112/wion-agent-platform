using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Tenancy;
using WionAgent.Runtime.Abstractions;
namespace WionAgent.Runtime.Infrastructure;

internal static class Db
{
    internal static Task<NpgsqlConnection> OpenAsync(NpgsqlDataSource db, ProjectScope scope, CancellationToken ct) =>
        ScopedPostgresConnection.OpenAsync(db, scope, ct);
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
