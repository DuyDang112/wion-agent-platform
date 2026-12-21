using Npgsql;
using WionAgent.Runtime.Abstractions.Operations;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Infrastructure identity; a shared pool can only discover its granted projects.</summary>
public sealed class ExecutionHostIdentity(ExecutionEnvironment identity)
{
    public ExecutionEnvironment Identity { get; } = identity;
    public bool Dedicated { get; } = Environment.GetEnvironmentVariable("WION_WORKER_MODE") == "dedicated";

    public int ShardCount { get; } = ReadShard("WION_WORKER_SHARD_COUNT", 1, 1, 16);
    public int ShardIndex { get; } = ReadShard("WION_WORKER_SHARD_INDEX", 0, 0, 15);

    public async Task<ProjectScope[]> DiscoverAsync(NpgsqlDataSource db, CancellationToken ct)
    {
        if (ShardIndex >= ShardCount) throw new InvalidOperationException("Invalid shard index.");
        if (Dedicated)
        {
            await using var scoped = await Db.OpenAsync(db, Identity.Scope, ct);
            await using var check = Db.Command(scoped, null, Identity.Scope, Guid.Empty, """
                SELECT EXISTS(SELECT 1 FROM execution.worker_credentials w JOIN execution.projects p USING(org,project)
                    WHERE org=@org AND project=@project AND pool=@pool AND token_hash=@hash AND enabled AND active)
                """, ("pool", Identity.Pool), ("hash", ExecutionEnvironment.HashToken(Identity.Token)));
            return (bool)(await check.ExecuteScalarAsync(ct))! ? [Identity.Scope] : [];
        }
        await using var c = await db.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand("SELECT org,project FROM execution.discover_projects(@pool,@hash,@count,@index)", c);
        cmd.Parameters.AddWithValue("pool", Identity.Pool);
        cmd.Parameters.AddWithValue("hash", ExecutionEnvironment.HashToken(Identity.Token));
        cmd.Parameters.AddWithValue("count", ShardCount);
        cmd.Parameters.AddWithValue("index", ShardIndex);
        try
        {
            return await ReadAsync(cmd, ct);
        }
        catch (PostgresException e) when (e.SqlState == "W1902")
        {
            throw new WorkerTopologyException();
        }
    }

    private static async Task<ProjectScope[]> ReadAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        await using var reader = await cmd.ExecuteReaderAsync(ct);
        var result = new List<ProjectScope>();
        while (await reader.ReadAsync(ct))
        {
            if (result.Count == 64) throw new WorkerTopologyException();
            result.Add(new(reader.GetGuid(0), reader.GetGuid(1)));
        }
        return result.ToArray();
    }

    private static int ReadShard(string name, int fallback, int min, int max)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (value is null) return fallback;
        return int.TryParse(value, out var parsed) && parsed >= min && parsed <= max
            ? parsed : throw new InvalidOperationException($"Invalid {name}.");
    }
}
