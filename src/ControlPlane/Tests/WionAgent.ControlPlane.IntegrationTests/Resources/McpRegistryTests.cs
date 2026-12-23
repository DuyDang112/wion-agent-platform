using System.Net.Http.Json;
using System.Net;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.ControlPlane.Tests.Resources.Fixtures;
using WionAgent.Persistence.Tests;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;
using static WionAgent.ControlPlane.Tests.Resources.Fixtures.ResourceTestFixture;

namespace WionAgent.ControlPlane.Tests.Resources;

[Collection(ControlPostgresCollection.Name)]
public sealed class McpRegistryTests(PlatformTestPostgres postgres)
{
    private const string Endpoint = Origin + "/mcp";

    private const string Canary = "p4-mcp-test-only-secret-canary";

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task Registry_ForeignServerOrDuplicatePin_DeniesWithoutAudit()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        using var environment = new ResourceTestEnvironment();
        environment.Set("WION_MCP_ENDPOINTS", Endpoint);
        await using var fixture = await StartAsync(postgres, ct);
        var observations = new ResourceTestObservations();
        await using var host = fixture.Instrument(observations);
        using var admin = fixture.CreateClient("platform-admin", host);
        var serverId = Guid.NewGuid();
        var connectionId = Guid.NewGuid();
        await Status(admin.PostAsJsonAsync(Project + "/mcp/servers", new
        {
            id = serverId,
            name = "p4-server",
            kind = "external",
            endpoint = Endpoint
        }, ct), HttpStatusCode.NoContent);
        var routes = $"/mcp/connections/{connectionId}";
        var connection = new
        {
            serverId,
            authMode = "bearer",
            enabled = true,
            expectedRevision = 0,
            secret = Canary
        };
        await AssertResponseAsync(
            admin.PutAsJsonAsync(Sibling + routes, connection, ct), HttpStatusCode.Conflict, Canary);
        await AssertResponseAsync(
            admin.PutAsJsonAsync(Project + routes, connection, ct), HttpStatusCode.NoContent, Canary);

        var tool = Guid.NewGuid();
        await RegisterToolAsync(admin, connectionId, tool, HttpStatusCode.NoContent, ct);
        await RegisterToolAsync(admin, connectionId, Guid.NewGuid(), HttpStatusCode.Conflict, ct);

        observations.ReadCommands.Clear();
        var metadata = await Body(admin.GetAsync(Project + "/mcp/tools", ct));
        var entry = Assert.Single(metadata.EnumerateArray());
        Assert.Equal("p4-synthetic@1", entry.GetProperty("reference").GetString());
        Assert.False(entry.GetProperty("enabled").GetBoolean());
        Assert.Single(observations.ReadCommands);
        await Status(admin.PutAsJsonAsync(Project + $"/mcp/tools/{tool}/permission",
            new
            {
                enabled = true,
                expectedRevision = 0
            }, ct), HttpStatusCode.NoContent);
        var grant = Assert.Single((await Body(admin.GetAsync(Project + "/mcp/tools", ct))).EnumerateArray());
        Assert.True(grant.GetProperty("enabled").GetBoolean());
        Assert.Equal(
            entry.GetProperty("capabilityVersionId").GetGuid(), grant.GetProperty("capabilityVersionId").GetGuid());

        var connections = await observations.MeasureAsync(() => admin.GetStringAsync(Project + "/mcp/connections", ct));
        var servers = await observations.MeasureAsync(() => admin.GetStringAsync(Project + "/mcp/servers", ct));
        Assert.DoesNotContain(Canary, connections);
        Assert.DoesNotContain(Canary, servers);
        Assert.DoesNotContain(Canary, await admin.GetStringAsync(Project + "/audit", ct));
        Assert.DoesNotContain(observations.Logs, message => message.Contains(Canary, StringComparison.Ordinal));

        var count = await fixture.ReadAsync<long>("""
            SELECT count(*) FROM control.audit WHERE org=@org AND project=@project AND action='mcp.tool.registered'
            """, tool, ct);
        Assert.Equal(1, count);
    }

    private static Task RegisterToolAsync(
        HttpClient client,
        Guid connectionId,
        Guid id,
        HttpStatusCode expected,
        CancellationToken cancellationToken) =>
        Status(client.PostAsJsonAsync(Project + "/mcp/tools", new
        {
            id,
            connectionId,
            name = "p4-synthetic",
            version = 1,
            remoteName = "lookup",
            description = "Synthetic read-only tool",
            inputSchema = Input,
            outputSchema = Output
        }, cancellationToken), expected);
}
