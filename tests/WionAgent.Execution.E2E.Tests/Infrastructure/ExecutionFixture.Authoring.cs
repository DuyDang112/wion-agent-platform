using Npgsql;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace WionAgent.Execution.Tests.Infrastructure;

public sealed partial class ExecutionFixture
{
    internal string ProjectPath => $"v1/organizations/{Tenant.Scope.OrganizationId}/projects/{Tenant.Scope.ProjectId}";

    internal async Task GrantFixtureOrganizationAdminAsync(TestTenant? tenant = null)
    {
        await using var connection = await _admin.OpenConnectionAsync();
        await using var grant = new NpgsqlCommand("""
            INSERT INTO control.org_members(org,subject,role) VALUES(@org,'local:platform-admin','admin')
            ON CONFLICT DO NOTHING
            """, connection);
        grant.Parameters.AddWithValue("org", (tenant ?? Tenant).Scope.OrganizationId);
        await grant.ExecuteNonQueryAsync();
    }

    internal async Task<AuthoringHarness> StartAuthoringAsync(
        TestTenant? selected = null,
        string? sharedOperator = null,
        bool enableTasks = false)
    {
        var tenant = selected ?? Tenant;
        if (sharedOperator is null)
        {
            await GrantFixtureProjectMembershipsAsync(tenant);
        }

        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var tokens = new[] { "reader", "editor", "publisher", "operator", "platform-admin" }
            .ToDictionary(role => role, _ => Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N"));
        var url = $"http://127.0.0.1:{port}";
        var env = new Dictionary<string, string>
        {
            ["ASPNETCORE_URLS"] = url,
            ["WION_CONNECTION"] = Required("WION_TEST_CONNECTION"),
            ["WION_CONTROL_CONNECTION"] = new Npgsql.NpgsqlConnectionStringBuilder(Required("WION_TEST_CONNECTION"))
            {
                Username = "wion_control",
                Password = "wion-control-local"
            }.ConnectionString,
            ["WION_ARTIFACT_KEY_ID"] = "e2e",
            ["WION_CREDENTIAL_KEY_BASE64"] = Convert.ToBase64String(SHA256.HashData(tenant.Key)),
            ["WION_CREDENTIAL_KEY_ID"] = "test-provider",
            ["WION_ARTIFACT_KEY_BASE64"] = Convert.ToBase64String(tenant.Key),
            ["WION_AUTH_MODE"] = "local",
            ["WION_MCP_ALLOW_LOOPBACK_HTTP"] = "true",
            ["WION_MCP_ENDPOINTS"] = _connectorOrigin + "/mcp",
            ["WION_SWAGGER_ENABLED"] = "true",
            ["WION_METRICS_ENABLED"] = "true",
            ["WION_WORKER_MODE"] = sharedOperator is null ? "dedicated" : "shared",
            ["WION_ORG_ID"] = tenant.Scope.OrganizationId.ToString(),
            ["WION_PROJECT_ID"] = tenant.Scope.ProjectId.ToString(),
            ["WION_OPERATOR_TOKEN"] = sharedOperator ?? tenant.Tokens["operator"]
        };
        if (enableTasks)
        {
            env["WION_TASK_ALLOW_LOCAL_HTTP"] = "true";
            env["WION_TASK_HTTP_ORIGINS"] = _connectorOrigin!;
        }
        foreach (var (role, token) in tokens)
        {
            env["WION_API_" + role.ToUpperInvariant().Replace('-', '_') + "_TOKEN"] = token;
        }

        var project = Path.Combine(_root, "src", "ControlPlane", "ControlPlane.Host");
        var dll = Path.Combine(project, "bin", _configuration, "net10.0", "WionAgent.ControlPlane.Host.dll");
        var harness = new AuthoringHarness(url, tokens, new WorkerProcess(_root, dll, env));
        try
        {
            await EventuallyAsync(async () =>
            {
                try
                {
                    using var response = await harness.Client.GetAsync("healthz");
                    return response.IsSuccessStatusCode ? "ready" : null;
                }
                catch (HttpRequestException)
                {
                    return null;
                }
            }, 15);
            return harness;
        }
        catch
        {
            await harness.DisposeAsync();
            throw;
        }
    }

    private async Task GrantFixtureProjectMembershipsAsync(TestTenant tenant)
    {
        await using var connection = await _admin.OpenConnectionAsync();
        await using var command = new NpgsqlCommand("""
            INSERT INTO control.project_directory(org,project,name)
            VALUES(@org,@project,'Execution fixture') ON CONFLICT DO NOTHING;
            INSERT INTO control.project_members(org,project,subject,role)
            SELECT @org,@project,'local:' || role,role
            FROM unnest(ARRAY['reader','editor','publisher','operator']) AS roles(role)
            ON CONFLICT DO NOTHING
            """, connection);
        command.Parameters.AddWithValue("org", tenant.Scope.OrganizationId);
        command.Parameters.AddWithValue("project", tenant.Scope.ProjectId);
        await command.ExecuteNonQueryAsync();
    }
}
