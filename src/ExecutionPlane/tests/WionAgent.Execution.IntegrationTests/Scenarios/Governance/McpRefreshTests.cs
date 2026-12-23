using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using WionAgent.Execution.Tests.Infrastructure;
using WionAgent.Runtime.Infrastructure;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios.Governance;

[Collection(ExecutionCollection.Name)]
public sealed class McpRefreshTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task ConcurrentRefreshCommitsOnceAndAReplacementReaderSeesTheRotatedCredential()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var ct = deadline.Token;
        using var tenant = await fixture.NewTenantAsync(ct);
        using var vault = new ProviderCredentialVault(Convert.ToBase64String(tenant.Key), "e2e");
        var scope = tenant.Scope;
        var id = Guid.NewGuid();
        var uri = new Uri("https://issuer.example.invalid/token");
        var route = new McpConnectionRoute(new("tools", new Uri("https://erp.example.invalid/mcp"), false),
            "bearer", "", "expired-access", uri, "", "", scope, 1, false, id, true);
        var access = vault.EncryptBound(McpRegistry.Aad(scope, id, 1, vault.KeyId), "expired-access");
        var refresh = vault.EncryptBound(McpRegistry.RefreshAad(scope, id, 1, 0, vault.KeyId),
            JsonSerializer.Serialize(new McpRefreshCredential("test-client", null, "original-refresh")));

        // Seed exactly the database state left by a successful PKCE exchange before token expiry.
        await using var admin = NpgsqlDataSource.Create(Environment.GetEnvironmentVariable("WION_TEST_ADMIN_CONNECTION")!);
        await using (var db = await admin.OpenConnectionAsync(ct))
        await using (var insert = new NpgsqlCommand("""
            INSERT INTO execution.mcp_servers(org,project,id,name,endpoint,server_kind,token_endpoint)
                VALUES(@org,@project,@server,'Synthetic ERP','https://erp.example.invalid/mcp','external','https://issuer.example.invalid/token');
            INSERT INTO execution.mcp_connections(org,project,id,server_id,auth_mode,key_id,encrypted,oauth_refresh,enabled,expires_at)
                VALUES(@org,@project,@id,@server,'bearer','e2e',@access,@refresh,true,clock_timestamp()-interval '1 second');
            """, db))
        {
            insert.Parameters.AddWithValue("org", scope.OrganizationId);
            insert.Parameters.AddWithValue("project", scope.ProjectId);
            insert.Parameters.AddWithValue("id", id);
            insert.Parameters.AddWithValue("server", Guid.NewGuid());
            insert.Parameters.AddWithValue("access", access);
            insert.Parameters.AddWithValue("refresh", refresh);
            await insert.ExecuteNonQueryAsync(ct);
        }

        var handler = new RefreshHandler();
        using var endpoint = new McpOAuthTokenEndpoint(new HttpClient(handler));
        var first = new McpRefreshStore(vault, endpoint);
        var other = new McpRefreshStore(vault, endpoint);
        var pending = first.GetAsync(route, Open, Allow, ct);
        await handler.Received.Task.WaitAsync(ct);
        var competing = other.GetAsync(route, Open, Allow, ct);
        handler.Release.TrySetResult();
        Assert.Equal("replacement-access", await pending);
        Assert.Equal("replacement-access", await competing);
        Assert.Equal("replacement-access", await new McpRefreshStore(vault, endpoint).GetAsync(route, Open, Allow, ct));
        Assert.Equal(1, handler.Attempts);
        await using var c = await Open(ct);
        await using var verify = new NpgsqlCommand("""
            SELECT refresh_generation=1 AND NOT refresh_claimed AND expires_at>statement_timestamp()
            FROM execution.mcp_connections WHERE id=@id
            """, c);
        verify.Parameters.AddWithValue("id", id);
        Assert.Equal(true, await verify.ExecuteScalarAsync(ct));

        async Task<NpgsqlConnection> Open(CancellationToken cancellation)
        {
            var db = await tenant.Db.OpenConnectionAsync(cancellation);
            try
            {
                await using var scoped = new NpgsqlCommand("SELECT set_config('wion.org', @org, false),set_config('wion.project', @project, false)", db);
                scoped.Parameters.AddWithValue("org", scope.OrganizationId.ToString());
                scoped.Parameters.AddWithValue("project", scope.ProjectId.ToString());
                await scoped.ExecuteNonQueryAsync(cancellation);
                return db;
            }
            catch
            {
                await db.DisposeAsync();
                throw;
            }
        }
    }

    private static Task<bool> Allow(CancellationToken _) => Task.FromResult(true);

    private sealed class RefreshHandler : HttpMessageHandler
    {
        private int attempts;
        internal int Attempts => Volatile.Read(ref attempts);
        internal TaskCompletionSource Received { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref attempts);
            var form = await request.Content!.ReadAsStringAsync(ct);
            Assert.Contains("grant_type=refresh_token", form);
            Assert.Contains("refresh_token=original-refresh", form);
            Received.TrySetResult();
            await Release.Task.WaitAsync(ct);
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { access_token = "replacement-access", refresh_token = "replacement-refresh", token_type = "Bearer", expires_in = 120 })
            };
        }
    }
}
