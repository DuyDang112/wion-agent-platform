using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Workflow.Definitions;
using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.Runtime.Infrastructure;

public static class DemoPublisher
{
    // Standard global text pricing snapshot. Full context cap, no tools, no premium tiers.
    public static ModelCostQuote RealQuote => new(DefaultExecutionProfile.RealPrice, 400_000, DefaultExecutionProfile.RealOutputTokens, 0.00000075m, 0.00000450m)
    { CachedInputUsdPerToken = 0.000000075m };
    public static async Task SetupAsync(NpgsqlDataSource admin, ProjectScope scope, IReadOnlyDictionary<string, string> tokens,
        decimal orgLimit, decimal projectLimit, CancellationToken ct)
    {
        if (scope.OrganizationId == Guid.Empty || scope.ProjectId == Guid.Empty || orgLimit < 0 || projectLimit < 0 ||
            tokens.Count != 6 || tokens.Keys.Any(p => p is not ("workflow" or "tool" or "agent" or "operator" or "activity" or "dispatch")) || tokens.Values.Any(t => t.Length < 24) || new[] { "workflow", "tool", "agent", "operator", "activity", "dispatch" }.Any(p => !tokens.TryGetValue(p, out var t) || t.Length < 24))
            throw new ArgumentException("Invalid bootstrap configuration.");
        await using var c = await Db.OpenAsync(admin, scope, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        async Task Execute(string sql, params (string, object)[] args)
        {
            await using var cmd = Db.Command(c, tx, scope, Guid.Empty, sql, args);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        // Deployment bootstrap can explicitly provision both built-in profiles for a new demo tenant.
        await using var org = Db.Command(c, tx, scope, Guid.Empty,
            "INSERT INTO control.organizations(org,name) VALUES(@org,'Bootstrap organization') ON CONFLICT DO NOTHING");
        if (await org.ExecuteNonQueryAsync(ct) == 1)
            await ModelEntitlementProvisioner.SeedOrganizationAsync(c, tx, scope, includeReal: true, ct);
        await using var project = Db.Command(c, tx, scope, Guid.Empty,
            "INSERT INTO execution.projects(org,project) VALUES(@org,@project) ON CONFLICT DO NOTHING");
        var newProject = await project.ExecuteNonQueryAsync(ct) == 1;
        await Execute("""
           INSERT INTO execution.budget_accounts(org,account,kind,limit_usd)
           VALUES(@org,@org,'org',@orglimit),(@org,@project,'project',@projectlimit) ON CONFLICT DO NOTHING
           """, ("orglimit", orgLimit), ("projectlimit", projectLimit));
        foreach (var (pool, token) in tokens)
        {
            // Rerunning bootstrap never re-enables revoked workers or silently rotates secrets.
            await Execute("INSERT INTO execution.worker_credentials(org,project,pool,token_hash) VALUES(@org,@project,@pool,@hash) ON CONFLICT DO NOTHING",
                ("pool", pool), ("hash", ExecutionEnvironment.HashToken(token)));
        }
        await SeedProfilesAsync(c, tx, scope, ct);
        if (newProject) await ModelEntitlementProvisioner.SeedProjectAsync(c, tx, scope, includeReal: true, ct);
        await tx.CommitAsync(ct);
    }

    public static async Task SeedProfilesAsync(NpgsqlConnection c, NpgsqlTransaction tx, ProjectScope scope, CancellationToken ct)
    {
        async Task Execute(string sql, params (string, object)[] args)
        {
            await using var cmd = Db.Command(c, tx, scope, Guid.Empty, sql, args);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        async Task<string> Version<T>(Guid id, string kind, T value)
        {
            var raw = PublishedCatalog.Encode(value); var digest = PublishedCatalog.Digest(raw);
            await Execute("""
              INSERT INTO execution.published_versions(org,project,version_id,kind,digest,canonical_json)
              VALUES(@org,@project,@id,@kind,@digest,@json) ON CONFLICT DO NOTHING
              """, ("id", id), ("kind", kind), ("digest", digest), ("json", raw));
            await using var check = Db.Command(c, tx, scope, Guid.Empty, """
              SELECT EXISTS(SELECT 1 FROM execution.published_versions WHERE org=@org AND project=@project
              AND version_id=@id AND kind=@kind AND digest=@digest AND canonical_json=@json)
              """, ("id", id), ("kind", kind), ("digest", digest), ("json", raw));
            if (!(bool)(await check.ExecuteScalarAsync(ct))!) throw new InvalidOperationException("Immutable version conflict.");
            return digest;
        }
        var agent = await Version(DefaultExecutionProfile.Agent, "agent", new PublishedAgentSpec(DefaultExecutionProfile.Instruction, DefaultExecutionProfile.InputSchema, DefaultExecutionProfile.OutputSchema));
        var tool = await Version(DefaultExecutionProfile.Tool, "tool", new PublishedToolSpec("lookup-order", true, DefaultExecutionProfile.InitialJson, DefaultExecutionProfile.OrderJson));
        var policy = await Version(DefaultExecutionProfile.Policy, "policy", new PublishedPolicySpec(false, false, 0, 1, false, false));
        foreach (var profile in new[]{(DefaultExecutionProfile.Deployment,DefaultExecutionProfile.Model,"mock",DefaultExecutionProfile.ModelName,DefaultExecutionProfile.Quote),
            (DefaultExecutionProfile.RealDeployment,DefaultExecutionProfile.RealModel,"openai",DefaultExecutionProfile.RealModelName,RealQuote)})
        {
            var price = await Version(profile.Item5.PriceVersionId, "price", profile.Item5);
            var model = await Version(profile.Item2, "model", new PublishedModelSpec(profile.Item3, profile.Item4, profile.Item5.MaxOutputTokens, profile.Item5.PriceVersionId));
            var m = new PublishedExecutionManifest(profile.Item1, DefaultExecutionProfile.Agent, agent, profile.Item2, model, DefaultExecutionProfile.Tool, tool, DefaultExecutionProfile.Policy, policy,
                profile.Item5.PriceVersionId, price, "wionagent.provider-profile.v1", DefaultExecutionProfile.Queue(scope, DefaultExecutionProfile.WorkflowQueue), true);
            var raw = PublishedCatalog.Encode(m); var digest = PublishedCatalog.Digest(raw);
            await Execute("INSERT INTO execution.deployments(org,project,deployment_id,digest,canonical_json) VALUES(@org,@project,@id,@digest,@json) ON CONFLICT DO NOTHING",
                ("id", profile.Item1), ("digest", digest), ("json", raw));
            await using (var check = Db.Command(c, tx, scope, Guid.Empty, "SELECT EXISTS(SELECT 1 FROM execution.deployments WHERE org=@org AND project=@project AND deployment_id=@id AND digest=@digest AND canonical_json=@json)",
                ("id", profile.Item1), ("digest", digest), ("json", raw)))
                if (!(bool)(await check.ExecuteScalarAsync(ct))!) throw new InvalidOperationException("Immutable deployment conflict.");
            await Execute("INSERT INTO execution.deployment_access(org,project,deployment_id) VALUES(@org,@project,@id) ON CONFLICT DO NOTHING", ("id", profile.Item1));
        }
    }
}
