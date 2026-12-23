using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Json;
using System.Net;
using System.Text;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.ControlPlane.Tests.Resources.Fixtures;
using WionAgent.Persistence.Tests;
using WionAgent.Runtime.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;
using static WionAgent.ControlPlane.Tests.Resources.Fixtures.ResourceTestFixture;

namespace WionAgent.ControlPlane.Tests.Resources;

[Collection(ControlPostgresCollection.Name)]
public sealed class McpOAuthTests(PlatformTestPostgres postgres)
{
    private const string Mcp = Origin + "/mcp";

    private const string Token = Origin + "/oauth/token";

    private const string Authorization = Origin + "/oauth/authorize";

    private const string Redirect = Origin + "/oauth/redirect";

    private const string Canary = "p4-oauth-client-secret-canary";

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task CompleteMcpOAuth_ExistingState_ConsumesBeforeExchangeAndRejectsReplay()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        using var environment = OAuthEnvironment();
        await using var fixture = await StartAsync(postgres, ct);
        var server = Guid.NewGuid();
        var connection = Guid.NewGuid();

        var observations = new ResourceTestObservations();
        using var exchange = new OAuthExchangeProbe(token => fixture.ReadAsync<long>("""
            SELECT count(*) FROM execution.mcp_oauth_states WHERE org=@org AND project=@project AND connection_id=@id
            """, connection, token));
        await using var host = fixture.Instrument(observations, services =>
        {
            services.RemoveAll<McpOAuthTokenEndpoint>();
            services.AddSingleton(_ => new McpOAuthTokenEndpoint(new HttpClient(exchange, disposeHandler: false)));
        });
        using var client = fixture.CreateClient("platform-admin", host);
        await RegisterAsync(client, server, connection, ct);

        var begin = await Body(client.PostAsJsonAsync(Project + "/mcp/oauth/begin", new
        {
            connectionId = connection,
            expectedRevision = 1,
            clientId = "synthetic-client",
            clientSecret = Canary
        }, ct));
        var url = begin.GetProperty("authorizationUrl").GetString()!;
        Assert.DoesNotContain(Canary, url);
        Assert.Equal(1, await fixture.ReadAsync<long>("""
            SELECT count(*) FROM execution.mcp_oauth_states WHERE org=@org AND project=@project AND connection_id=@id
            """, connection, ct));
        var state = QueryHelpers.ParseQuery(new Uri(url).Query)["state"].ToString();
        var complete = new
        {
            state,
            code = "p4-synthetic-code"
        };
        await AssertResponseAsync(client.PostAsJsonAsync(Project + "/mcp/oauth/complete", complete, ct),
            HttpStatusCode.NoContent, Canary);
        var replay = await Body(client.PostAsJsonAsync(Project + "/mcp/oauth/complete", complete, ct),
            HttpStatusCode.Conflict);
        Assert.Equal("oauth_state_invalid", replay.GetProperty("code").GetString());
        Assert.Equal(1, exchange.Calls);

        var metadata = await Body(client.GetAsync(Project + "/mcp/connections", ct));
        var row = Assert.Single(metadata.EnumerateArray());
        Assert.True(row.GetProperty("enabled").GetBoolean());
        Assert.Equal(2, row.GetProperty("revision").GetInt64());
        Assert.DoesNotContain(Canary, metadata.GetRawText());
        Assert.DoesNotContain(observations.Logs, entry => entry.Contains(Canary, StringComparison.Ordinal));
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task CompleteMcpOAuth_ExpiredState_LeavesConnectionUnchanged()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        using var environment = OAuthEnvironment();
        await using var fixture = await StartAsync(postgres, ct);
        var connection = Guid.NewGuid();
        using var exchange = new OAuthExchangeProbe(_ => Task.FromResult(0L));
        await using var host = fixture.Instrument(new ResourceTestObservations(), services =>
        {
            services.RemoveAll<McpOAuthTokenEndpoint>();
            services.AddSingleton(_ => new McpOAuthTokenEndpoint(new HttpClient(exchange, disposeHandler: false)));
        });
        using var client = fixture.CreateClient("platform-admin", host);
        await RegisterAsync(client, Guid.NewGuid(), connection, ct);
        var begin = await Body(client.PostAsJsonAsync(Project + "/mcp/oauth/begin", new
        {
            connectionId = connection,
            expectedRevision = 1,
            clientId = "synthetic-client"
        }, ct));
        var url = new Uri(begin.GetProperty("authorizationUrl").GetString()!);
        var state = QueryHelpers.ParseQuery(url.Query)["state"].ToString();

        var expired = await fixture.ReadAsync<Guid>("""
            UPDATE execution.mcp_oauth_states SET expires_at=statement_timestamp()-interval '1 second'
            WHERE org=@org AND project=@project AND connection_id=@id
            RETURNING connection_id
            """, connection, ct);
        Assert.Equal(connection, expired);
        var response = await Body(client.PostAsJsonAsync(Project + "/mcp/oauth/complete", new
        {
            state,
            code = "synthetic-expired-code"
        }, ct), HttpStatusCode.Conflict);
        Assert.Equal("oauth_state_invalid", response.GetProperty("code").GetString());
        Assert.Equal(0, exchange.Calls);
        var metadata = await Body(client.GetAsync(Project + "/mcp/connections", ct));
        var saved = Assert.Single(metadata.EnumerateArray());
        Assert.False(saved.GetProperty("enabled").GetBoolean());
        Assert.Equal(1, saved.GetProperty("revision").GetInt64());
    }

    private static async Task RegisterAsync(
        HttpClient client,
        Guid server,
        Guid connection,
        CancellationToken cancellationToken)
    {
        await Status(client.PostAsJsonAsync(Project + "/mcp/servers", new
        {
            id = server,
            name = "p4-oauth",
            kind = "external",
            endpoint = Mcp,
            tokenEndpoint = Token,
            authorizationEndpoint = Authorization,
            redirectUri = Redirect
        }, cancellationToken), HttpStatusCode.NoContent);

        await Status(client.PutAsJsonAsync(Project + $"/mcp/connections/{connection}", new
        {
            serverId = server,
            authMode = "bearer",
            enabled = false,
            expectedRevision = 0
        }, cancellationToken), HttpStatusCode.NoContent);
    }

    private static ResourceTestEnvironment OAuthEnvironment()
    {
        var environment = new ResourceTestEnvironment();
        environment.Set("WION_MCP_ENDPOINTS", Mcp);
        environment.Set("WION_MCP_TOKEN_ENDPOINTS", Token);
        environment.Set("WION_MCP_AUTHORIZATION_ENDPOINTS", Authorization);
        environment.Set("WION_MCP_REDIRECT_URIS", Redirect);
        environment.Set("WION_MCP_OAUTH_ROUTES", string.Join('|', Mcp, Token, Authorization, Redirect));
        return environment;
    }

    private sealed class OAuthExchangeProbe(Func<CancellationToken, Task<long>> remaining) : HttpMessageHandler
    {
        internal int Calls
        {
            get; private set;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            Assert.Equal(Token, request.RequestUri!.AbsoluteUri);
            Assert.Equal(0, await remaining(cancellationToken));
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    """{"token_type":"Bearer","access_token":"p4-synthetic-access-token","expires_in":600}""",
                    Encoding.UTF8,
                    "application/json")
            };
        }
    }
}
