using Npgsql;
using WionAgent.Runtime.Infrastructure;
using Xunit;

namespace WionAgent.Execution.Tests.Infrastructure;

public sealed partial class ExecutionFixture
{
    internal async Task AssertShardPartitionAsync()
    {
        Assert.NotNull(_sharedTokens);
        await using var admin = await _admin.OpenConnectionAsync();
        await using (var cmd = new NpgsqlCommand("UPDATE execution.worker_pool_topology SET shard_count=2 WHERE pool='agent'", admin))
            await cmd.ExecuteNonQueryAsync();
        try
        {
            await using var runtime = await _db.OpenConnectionAsync();
            async Task<HashSet<(Guid, Guid)>> Read(int count, int index)
            {
                await using var cmd = new NpgsqlCommand("SELECT org,project FROM execution.discover_projects('agent',@hash,@count,@index)", runtime);
                cmd.Parameters.AddWithValue("hash", ExecutionEnvironment.HashToken(_sharedTokens!["agent"]));
                cmd.Parameters.AddWithValue("count", count);
                cmd.Parameters.AddWithValue("index", index);
                await using var r = await cmd.ExecuteReaderAsync();
                HashSet<(Guid, Guid)> rows = [];
                while (await r.ReadAsync())
                    rows.Add((r.GetGuid(0), r.GetGuid(1)));
                return rows;
            }
            var first = await Read(2, 0);
            var second = await Read(2, 1);
            Assert.Empty(first.Intersect(second));
            Assert.True(first.Count + second.Count >= 2);
            var error = await Assert.ThrowsAsync<PostgresException>(() => Read(1, 0));
            Assert.Equal("W1902", error.SqlState);
        }
        finally
        {
            await using var reset = new NpgsqlCommand("UPDATE execution.worker_pool_topology SET shard_count=1 WHERE pool='agent'", admin);
            await reset.ExecuteNonQueryAsync();
        }
    }
}
