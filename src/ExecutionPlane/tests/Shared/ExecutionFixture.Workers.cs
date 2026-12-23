using System.Globalization;

namespace WionAgent.Execution.Tests.Infrastructure;

public sealed partial class ExecutionFixture
{
    private static readonly string[] DedicatedWorkers = ["Task", "Agent", "DurableDispatch"];
    private readonly Dictionary<string, WorkerProcess> _workers = new(StringComparer.Ordinal);

    internal void Start(
        string worker,
        string? fault = null,
        bool mutations = true,
        int? probePort = null,
        int? taskProjectSlots = null,
        bool enableTasks = false,
        bool legacyOrderModule = true,
        bool shared = false)
    {
        var (application, pool) = worker switch
        {
            "Workflow" => ("Execution.Workflow", "task"),
            "Task" or "TaskExecutionOnly" => ("Execution.Task", "task"),
            "Agent" => ("Execution.Agent", "agent"),
            "DurableDispatch" or "DurableDispatchReplica" => ("DurableDispatch", "dispatch"),
            _ => throw new ArgumentOutOfRangeException(nameof(worker))
        };

        if (_workers.ContainsKey(worker))
        {
            throw new InvalidOperationException("Worker already running.");
        }

        var env = WorkerEnvironment(pool);
        if (shared)
        {
            env["WION_WORKER_MODE"] = "shared";
            env.Remove("WION_ORG_ID");
            env.Remove("WION_PROJECT_ID");
        }

        if (probePort is { } port)
        {
            env["WION_WORKER_PROBE_PORT"] = port.ToString(CultureInfo.InvariantCulture);
        }

        if (worker == "TaskExecutionOnly")
        {
            env["WION_TASK_QUEUES"] = "execution";
        }

        if (application == "Execution.Task")
        {
            ConfigureTaskWorker(env, mutations, taskProjectSlots, enableTasks, legacyOrderModule);
        }

        if (application is "Execution.Task" or "Execution.Agent")
        {
            env["WION_CONNECTOR_BASE_URL"] = _connectorOrigin!;
            env["WION_ALLOW_LOCAL_HTTP"] = "true";
        }

        var process = new WorkerProcess(_root, application, _configuration, env, fault);
        _workers.Add(worker, process);
    }

    private Dictionary<string, string> WorkerEnvironment(string pool) => new()
    {
        ["WION_CONNECTION"] = Required("WION_TEST_CONNECTION"),
        ["WION_WORKER_MODE"] = "dedicated",
        ["WION_ORG_ID"] = Tenant.Scope.OrganizationId.ToString(),
        ["WION_PROJECT_ID"] = Tenant.Scope.ProjectId.ToString(),
        ["WION_ARTIFACT_KEY_ID"] = "e2e",
        ["WION_ARTIFACT_KEY_BASE64"] = Convert.ToBase64String(Tenant.Key),
        ["TEMPORAL_ADDRESS"] = Required("WION_TEST_TEMPORAL_ADDRESS"),
        ["TEMPORAL_NAMESPACE"] = Environment.GetEnvironmentVariable("WION_TEST_TEMPORAL_NAMESPACE") ?? "default",
        [$"WION_{pool.ToUpperInvariant()}_TOKEN"] = Tenant.Tokens[pool]
    };

    private void ConfigureTaskWorker(
        Dictionary<string, string> env,
        bool mutations,
        int? projectSlots,
        bool enableTasks,
        bool legacyOrderModule)
    {
        env["WION_ENABLE_MUTATIONS"] = mutations ? "true" : "false";
        if (!legacyOrderModule)
        {
            env["WION_ENABLE_LEGACY_ORDER_MODULE"] = "false";
        }

        if (projectSlots is { } slots)
        {
            env["WION_TASK_PROJECT_SLOTS"] = slots.ToString(CultureInfo.InvariantCulture);
        }

        if (enableTasks)
        {
            env["WION_TASK_ALLOW_LOCAL_HTTP"] = "true";
            env["WION_TASK_HTTP_ORIGINS"] = _connectorOrigin!;
            env["WION_CREDENTIAL_KEY_BASE64"] = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Tenant.Key));
            env["WION_CREDENTIAL_KEY_ID"] = "test-provider";
        }
    }

    internal async Task StopAsync(
        string worker,
        bool graceful = false)
    {
        if (_workers.Remove(worker, out var process))
        {
            await using (process)
            {
                if (graceful)
                {
                    await process.ShutdownAsync();
                }
            }
        }
    }
}
