using WionAgent.ControlPlane.Tests.Definitions.Fixtures;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.Tests;
using Xunit;
using static WionAgent.ControlPlane.Tests.Definitions.Fixtures.DraftTestFixture;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Definitions;

[Collection(ControlPostgresCollection.Name)]
public sealed class TaskVersionReadTests(PlatformTestPostgres postgres)
{
    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task ListVersionsForTask_CuratedTool_ProjectsLegacyJsonAndLivePermission()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        await fixture.ExecuteOwnerAsync("""
            INSERT INTO execution.mcp_servers(org, project, id, name, endpoint, server_kind)
            VALUES(@org, @project, @id, 'p3', 'https://example.invalid/mcp', 'external');
            INSERT INTO execution.mcp_connections(org, project, id, server_id, auth_mode, key_id)
            VALUES(@org, @project, @id, @id, 'bearer', 'fixture');
            INSERT INTO execution.mcp_tools(
                org, project, id, connection_id, capability_version, remote_name, description, capability_json, digest)
            VALUES(@org, @project, @id, @id, @id, 'p3', '', '{"Reference":"p3@1"}',
                encode(sha256(convert_to('{"Reference":"p3@1"}', 'UTF8')), 'hex'));
            INSERT INTO execution.tool_permissions(org, project, tool_id, enabled, revision)
            VALUES(@org, @project, @id, false, 7);
            """, ct);

        using var client = fixture.Client();
        var route = $"/tasks/{DraftId}/versions";
        var versions = await Body(client.GetAsync(fixture.Project + route, ct));
        var tool = Assert.Single(versions.EnumerateArray());
        Assert.Equal("p3@1", tool.GetProperty("reference").GetString());
        Assert.Equal("mcp", tool.GetProperty("kind").GetString());
        Assert.Equal(DraftId, tool.GetProperty("versionId").GetGuid());
        Assert.False(tool.GetProperty("enabled").GetBoolean());
        Assert.Equal(7, tool.GetProperty("permissionRevision").GetInt64());

        var foreign = await Body(client.GetAsync(ProjectPath(ControlTestDatabase.B) + route, ct));
        Assert.Empty(foreign.EnumerateArray());
    }
}
