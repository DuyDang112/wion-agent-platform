using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Explicit initial grants. Never alters an existing grant or restores a revoked parent.</summary>
public static class ModelEntitlementProvisioner
{
    public static async Task SeedOrganizationAsync(NpgsqlConnection c, NpgsqlTransaction tx,
        ProjectScope scope, bool includeReal, CancellationToken ct)
    {
        await using (var provider = Db.Command(c, tx, scope, Guid.Empty, """
            INSERT INTO execution.organization_model_providers(org,provider,enabled)
            VALUES(@org,'mock',true) ON CONFLICT DO NOTHING
            """))
            await provider.ExecuteNonQueryAsync(ct);
        await ExecuteAsync(c, tx, scope, """
            INSERT INTO execution.organization_model_access(org,model_version)
            SELECT @org, model_version FROM execution.platform_model_catalog
            WHERE model_version=ANY(@ids) AND enabled
            ON CONFLICT DO NOTHING
            """, includeReal, ct);
    }

    // Bootstrap has already written the exact immutable project profile snapshots.
    public static Task SeedProjectAsync(NpgsqlConnection c, NpgsqlTransaction tx,
        ProjectScope scope, bool includeReal, CancellationToken ct) =>
        ExecuteAsync(c, tx, scope, """
            INSERT INTO execution.project_model_access(org,project,model_version,price_version)
            SELECT @org,@project,m.model_version,m.price_version
            FROM execution.platform_model_catalog m
            JOIN execution.organization_model_access o USING(model_version)
            WHERE o.org=@org AND o.enabled AND m.enabled AND m.model_version=ANY(@ids)
            ON CONFLICT DO NOTHING
            """, includeReal, ct);

    private static async Task ExecuteAsync(NpgsqlConnection c, NpgsqlTransaction tx, ProjectScope scope,
        string sql, bool includeReal, CancellationToken ct)
    {
        Guid[] ids = includeReal ? [DefaultExecutionProfile.Model, DefaultExecutionProfile.RealModel] : [DefaultExecutionProfile.Model];
        foreach (var id in ids.Order())
            await ModelRegistry.LockAsync(c, tx, id, exclusive: false, ct);
        await using var cmd = Db.Command(c, tx, scope, Guid.Empty, sql, ("ids", ids));
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
