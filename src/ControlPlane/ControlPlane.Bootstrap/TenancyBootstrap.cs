using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Infrastructure;

internal static class TenancyBootstrap
{
    internal static async Task InitializeAsync(NpgsqlDataSource admin, ProjectScope scope,
        IReadOnlyDictionary<string, string> tokens, CancellationToken ct)
    {
        await using var c = await admin.OpenConnectionAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        async Task<int> Execute(string sql, params (string, object)[] args)
        {
            await using var cmd = new NpgsqlCommand(sql, c, tx);
            cmd.Parameters.AddWithValue("org", scope.OrganizationId);
            cmd.Parameters.AddWithValue("project", scope.ProjectId);
            foreach (var (key, value) in args) cmd.Parameters.AddWithValue(key, value);
            return await cmd.ExecuteNonQueryAsync(ct);
        }
        foreach (var (pool, token) in tokens)
        {
            var hash = ExecutionEnvironment.HashToken(token);
            await Execute("INSERT INTO execution.worker_pool_templates(pool,token_hash) VALUES(@pool,@hash) ON CONFLICT DO NOTHING", ("pool", pool), ("hash", hash));
            await using var check = new NpgsqlCommand("SELECT token_hash FROM execution.worker_pool_templates WHERE pool=@pool", c, tx);
            check.Parameters.AddWithValue("pool", pool);
            if ((string?)await check.ExecuteScalarAsync(ct) != hash) throw new InvalidOperationException("Worker pool credential rotation requires explicit migration.");
        }
        await Execute("INSERT INTO control.organizations(org,name) VALUES(@org,'Demo organization') ON CONFLICT DO NOTHING");
        await Execute("INSERT INTO control.project_directory(org,project,name) VALUES(@org,@project,'Demo project') ON CONFLICT DO NOTHING");
        // Receipt prevents a bootstrap restart from regranting intentionally revoked membership.
        if (await Execute("INSERT INTO control.bootstrap_receipts(org,project) VALUES(@org,@project) ON CONFLICT DO NOTHING") == 1)
        {
            var local = Environment.GetEnvironmentVariable("WION_BOOTSTRAP_LOCAL_MEMBERS") == "true";
            var adminSubject = local ? "local:platform-admin" : Environment.GetEnvironmentVariable("WION_BOOTSTRAP_ADMIN_SUBJECT");
            if (adminSubject is not { Length: > 0 and <= 256 }) throw new InvalidOperationException("Configure bootstrap administrator subject.");
            await Execute("INSERT INTO control.org_members(org,subject,role) VALUES(@org,@subject,'admin') ON CONFLICT DO NOTHING", ("subject", adminSubject));
            if (local)
                foreach (var role in new[] { "reader", "editor", "publisher", "operator" })
                    await Execute("INSERT INTO control.project_members(org,project,subject,role) VALUES(@org,@project,@subject,@role) ON CONFLICT DO NOTHING", ("subject", "local:" + role), ("role", role));
        }
        await tx.CommitAsync(ct);
    }
}
