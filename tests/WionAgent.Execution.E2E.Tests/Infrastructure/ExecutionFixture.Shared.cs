using Npgsql;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.Execution.E2E.Tests.Infrastructure;

public sealed partial class ExecutionFixture
{
    private Dictionary<string, string>? _sharedTokens;

    internal async Task<SharedPlatformHarness> StartSharedPlatformAsync(bool workers = true, bool enableTasks = false)
    {
        if (_sharedTokens is null)
        {
            _sharedTokens = new[] { "workflow", "activity", "agent", "tool", "dispatch", "operator" }.ToDictionary(p => p, _ => Guid.NewGuid().ToString("N"));
            await using var c = await _admin.OpenConnectionAsync();
            foreach (var (pool, token) in _sharedTokens)
            {
                await using var cmd = new NpgsqlCommand("INSERT INTO execution.worker_pool_templates(pool,token_hash) VALUES(@pool,@hash)", c);
                cmd.Parameters.AddWithValue("pool", pool);
                cmd.Parameters.AddWithValue("hash", ExecutionEnvironment.HashToken(token));
                await cmd.ExecuteNonQueryAsync();
            }
        }
        var api = await StartAuthoringAsync(sharedOperator: _sharedTokens["operator"], enableTasks: enableTasks);
        var processes = new List<WorkerProcess>();
        try
        {
            if (workers)
                foreach (var (host, pools) in new (string, string[])[]
                {
                    ("Execution.Task", ["workflow", "activity", "tool"]),
                    ("Execution.Agent", ["agent"]),
                    ("DurableDispatch", ["dispatch"])
                })
                {
                    var env = new Dictionary<string, string>
                    {
                        ["WION_CONNECTION"] = Required("WION_TEST_CONNECTION"),
                        ["WION_WORKER_MODE"] = "shared",
                        ["WION_ARTIFACT_KEY_ID"] = "e2e",
                        ["WION_CREDENTIAL_KEY_ID"] = "test-provider",
                        ["WION_CREDENTIAL_KEY_BASE64"] = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Tenant.Key)),
                        ["WION_MCP_ALLOW_LOOPBACK_HTTP"] = "true",
                        ["WION_MCP_ENDPOINTS"] = _connectorOrigin + "/mcp",
                        ["WION_ARTIFACT_KEY_BASE64"] = Convert.ToBase64String(Tenant.Key),
                        ["TEMPORAL_ADDRESS"] = Required("WION_TEST_TEMPORAL_ADDRESS"),
                        ["TEMPORAL_NAMESPACE"] = Environment.GetEnvironmentVariable("WION_TEST_TEMPORAL_NAMESPACE") ?? "default",
                        ["WION_CONNECTOR_BASE_URL"] = _connectorOrigin!,
                        ["WION_ALLOW_LOCAL_HTTP"] = "true"
                    };
                    foreach (var pool in pools)
                        env["WION_" + pool.ToUpperInvariant() + "_TOKEN"] = _sharedTokens[pool];
                    processes.Add(new WorkerProcess(_root, host, _configuration, env, null));
                }
            return new SharedPlatformHarness(api, processes);
        }
        catch
        {
            foreach (var process in processes) await process.DisposeAsync();
            await api.DisposeAsync();
            throw;
        }
    }
}

internal sealed class SharedPlatformHarness(AuthoringHarness api, List<WorkerProcess> processes) : IAsyncDisposable
{
    internal AuthoringHarness Api => api;
    internal string Diagnostics => string.Join("\n", processes.Select(p => p.Diagnostics));
    public async ValueTask DisposeAsync()
    {
        foreach (var process in processes) await process.DisposeAsync();
        await api.DisposeAsync();
    }
}
