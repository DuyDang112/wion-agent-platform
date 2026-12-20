using Npgsql;

namespace WionAgent.ControlPlane.Api;

/// <summary>Copy only the exact immutable platform snapshots to the project publication namespace.</summary>
internal static class ProjectModelSnapshot
{
    internal static async Task<bool> CopyAsync(NpgsqlConnection c, NpgsqlTransaction tx, (string, object)[] args, CancellationToken ct)
    {
        await DirectorySql.ExecuteAsync(c, tx, """
            INSERT INTO execution.published_versions(org,project,version_id,kind,digest,canonical_json)
            SELECT @org,@project,v.id,v.kind,v.digest,v.raw
            FROM execution.platform_model_catalog m
            CROSS JOIN LATERAL (VALUES(m.model_version,'model',m.model_digest,m.model_json),
                (m.price_version,'price',m.price_digest,m.price_json)) v(id,kind,digest,raw)
            WHERE m.model_version=@id ON CONFLICT DO NOTHING
            """, ct, args);
        await using var check = DirectorySql.Command(c, tx, """
            SELECT count(*)=2 FROM execution.platform_model_catalog m
            CROSS JOIN LATERAL (VALUES(m.model_version,'model',m.model_digest,m.model_json),
                (m.price_version,'price',m.price_digest,m.price_json)) v(id,kind,digest,raw)
            JOIN execution.published_versions p ON p.org=@org AND p.project=@project AND p.version_id=v.id
                AND p.kind=v.kind AND p.digest=v.digest AND p.canonical_json=v.raw
            WHERE m.model_version=@id
            """, args);
        return await check.ExecuteScalarAsync(ct) is true;
    }
}
