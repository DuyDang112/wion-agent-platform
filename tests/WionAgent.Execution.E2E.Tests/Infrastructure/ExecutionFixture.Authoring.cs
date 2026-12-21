using System.Net;
using System.Net.Sockets;

namespace WionAgent.Execution.E2E.Tests.Infrastructure;

public sealed partial class ExecutionFixture
{
    internal async Task<AuthoringHarness> StartAuthoringAsync(TestTenant? selected = null, string? sharedOperator = null,
        bool enableTasks = false)
    {
        var tenant = selected ?? Tenant;
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var tokens = new[] { "reader", "editor", "publisher", "operator", "platform-admin" }.ToDictionary(r => r, _ => Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"));
        var url = $"http://127.0.0.1:{port}";
        var env = new Dictionary<string, string>
        {
            ["ASPNETCORE_URLS"] = url,
            ["WION_CONNECTION"] = Required("WION_TEST_CONNECTION"),
            ["WION_CONTROL_CONNECTION"] = new Npgsql.NpgsqlConnectionStringBuilder(Required("WION_TEST_CONNECTION"))
            { Username = "wion_control", Password = "wion-control-local" }.ConnectionString,
            ["WION_ARTIFACT_KEY_ID"] = "e2e",
            ["WION_CREDENTIAL_KEY_BASE64"] = Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(tenant.Key)),
            ["WION_CREDENTIAL_KEY_ID"] = "test-provider",
            ["WION_ARTIFACT_KEY_BASE64"] = Convert.ToBase64String(tenant.Key),
            ["WION_AUTH_MODE"] = "local",
            ["WION_MCP_ALLOW_LOOPBACK_HTTP"] = "true",
            ["WION_MCP_ENDPOINTS"] = _connectorOrigin + "/mcp",
            ["WION_LEGACY_PROJECT_ROUTES"] = sharedOperator is null ? "true" : "false",
            ["WION_SWAGGER_ENABLED"] = "true",
            ["WION_METRICS_ENABLED"] = "true",
            ["WION_WORKER_MODE"] = sharedOperator is null ? "dedicated" : "shared",
            ["WION_ORG_ID"] = tenant.Scope.OrganizationId.ToString(),
            ["WION_PROJECT_ID"] = tenant.Scope.ProjectId.ToString(),
            ["WION_OPERATOR_TOKEN"] = sharedOperator ?? tenant.Tokens["operator"]
        };
        if (enableTasks)
        {
            env["WION_ENABLE_DECLARATIVE_TASKS"] = "true";
            env["WION_TASK_ALLOW_LOCAL_HTTP"] = "true";
            env["WION_TASK_HTTP_ORIGINS"] = _connectorOrigin!;
        }
        foreach (var (role, token) in tokens) env["WION_API_" + role.ToUpperInvariant().Replace('-', '_') + "_TOKEN"] = token;
        var dll = Path.Combine(_root, "src", "ControlPlane", "ControlPlane.Api", "bin", _configuration,
            "net10.0", "WionAgent.ControlPlane.Api.dll");
        var harness = new AuthoringHarness(new WorkerProcess(_root, dll, env), url, tokens);
        try
        {
            await EventuallyAsync(async () =>
            {
                try
                {
                    using var response = await harness.Client.GetAsync("healthz");
                    return response.IsSuccessStatusCode ? "ready" : null;
                }
                catch (HttpRequestException) { return null; }
            }, 15);
            return harness;
        }
        catch { await harness.DisposeAsync(); throw; }
    }
}
