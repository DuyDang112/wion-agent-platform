using Microsoft.EntityFrameworkCore;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Api;

/// <summary>Dedicated non-owner pool. Set scope on every checkout; Npgsql resets on close.</summary>
internal sealed class ControlDatabase(ControlConnectionPool pool, ProjectScope scope)
{
    internal ProjectScope Scope { get; } = scope;
    internal NpgsqlDataSource Source => pool.Source;

    internal Task<NpgsqlConnection> OpenAsync(CancellationToken ct) =>
        pool.OpenAsync(Scope.OrganizationId, Scope.ProjectId, ct);

    internal NpgsqlCommand Command(NpgsqlConnection c, NpgsqlTransaction? tx, string sql, params (string, object)[] parameters)
    {
        var cmd = new NpgsqlCommand(sql, c, tx);
        cmd.Parameters.AddWithValue("org", Scope.OrganizationId);
        cmd.Parameters.AddWithValue("project", Scope.ProjectId);
        foreach (var (key, value) in parameters) cmd.Parameters.AddWithValue(key, value);
        return cmd;
    }
    internal async Task<T> ReadAsync<T>(Func<ControlReadDbContext, CancellationToken, Task<T>> read, CancellationToken ct)
    {
        await using var c = await OpenAsync(ct);
        await using var context = new ControlReadDbContext(new DbContextOptionsBuilder<ControlReadDbContext>()
            .UseNpgsql(c).UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking).Options, Scope);
        return await read(context, ct);
    }
    internal async Task AuditAsync(NpgsqlConnection c, NpgsqlTransaction tx, string actor, string action,
        Guid target, long? revision, CancellationToken ct)
    {
        await using var cmd = Command(c, tx, """
            INSERT INTO control.audit(org,project,id,actor,action,target_id,revision)
            VALUES(@org,@project,@id,@actor,@action,@target,@revision)
            """, ("id", Guid.NewGuid()), ("actor", actor), ("action", action), ("target", target));
        cmd.Parameters.Add("revision", NpgsqlTypes.NpgsqlDbType.Bigint).Value = (object?)revision ?? DBNull.Value;
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
