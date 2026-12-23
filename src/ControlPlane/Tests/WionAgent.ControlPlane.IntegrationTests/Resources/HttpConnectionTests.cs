using System.Net.Http.Json;
using System.Net;
using System.Text.Json;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.ControlPlane.Tests.Resources.Fixtures;
using WionAgent.Persistence.Tests;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;
using static WionAgent.ControlPlane.Tests.Resources.Fixtures.ResourceTestFixture;

namespace WionAgent.ControlPlane.Tests.Resources;

[Collection(ControlPostgresCollection.Name)]
public sealed class HttpConnectionTests(PlatformTestPostgres postgres)
{
    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task BindConnection_ForeignProject_DeniesBinding()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        using var environment = HttpEnvironment();
        await using var fixture = await StartAsync(postgres, ct);
        using var admin = fixture.CreateClient();
        var definition = Definition();
        var published = await fixture.PublishAsync(admin, definition, ct);
        var id = published.GetProperty("connectionId").GetGuid();
        var version = published.GetProperty("connectionVersionId").GetGuid();
        await Status(admin.PostAsJsonAsync(
            Sibling + $"/connections/{id}/operations/publish",
            new
            {
                connectionVersionId = version,
                operation = definition.Operations[0]
            },
            ct), HttpStatusCode.NotFound);
        await AssertResponseAsync(admin.PutAsJsonAsync(
            Sibling + $"/connections/{id}/credential",
            new
            {
                connectionVersionId = version,
                expectedRevision = 1,
                secret = Canary
            },
            ct), HttpStatusCode.NotFound, Canary);
        await Status(admin.PostAsJsonAsync(Sibling + "/tasks/validate", HttpTask("p4-erp@1"), ct),
            HttpStatusCode.UnprocessableEntity);

        var foreign = await Body(admin.GetAsync(Sibling + "/connections", ct));
        Assert.Empty(foreign.EnumerateArray());
        var original = Assert.Single((await Body(admin.GetAsync(Project + "/connections", ct))).EnumerateArray());
        Assert.Equal(1, original.GetProperty("revision").GetInt64());
        Assert.False(original.GetProperty("hasCredential").GetBoolean());
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task DisableConnection_ExistingReference_PreservesHistory()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        using var environment = HttpEnvironment();
        await using var fixture = await StartAsync(postgres, ct);
        using var admin = fixture.CreateClient();
        var first = await fixture.PublishAsync(admin, Definition(), ct);
        var id = first.GetProperty("connectionId").GetGuid();
        var version = first.GetProperty("connectionVersionId").GetGuid();
        var immutable = await ReadVersionAsync(fixture, version, ct);
        var second = await fixture.PublishAsync(admin, Definition(2), ct);
        Assert.Equal(id, second.GetProperty("connectionId").GetGuid());
        Assert.NotEqual(version, second.GetProperty("connectionVersionId").GetGuid());
        var replay = await fixture.PublishAsync(admin, Definition(), ct);
        Assert.True(JsonElement.DeepEquals(first, replay));

        await AssertResponseAsync(admin.PutAsJsonAsync(
            Project + $"/connections/{id}/credential",
            new
            {
                connectionVersionId = version,
                expectedRevision = 1,
                secret = Canary
            },
            ct), HttpStatusCode.OK, Canary);
        await Status(admin.PostAsJsonAsync(Project + "/tasks/validate", HttpTask("p4-erp@1"), ct), HttpStatusCode.OK);
        var state = Project + $"/connections/{id}/state";
        var revoked = await Body(admin.PutAsJsonAsync(state, new
        {
            expectedRevision = 2,
            enabled = false
        }, ct));
        Assert.Equal(3, revoked.GetProperty("revision").GetInt64());
        await Status(admin.PutAsJsonAsync(state, new
        {
            expectedRevision = 2,
            enabled = true
        }, ct),
            HttpStatusCode.Conflict);
        await Status(admin.PostAsJsonAsync(Project + "/tasks/validate", HttpTask("p4-erp@1"), ct),
            HttpStatusCode.UnprocessableEntity);
        Assert.Equal(immutable, await ReadVersionAsync(fixture, version, ct));
        var entry = Assert.Single((await Body(admin.GetAsync(Project + "/connections", ct))).EnumerateArray());
        Assert.False(entry.GetProperty("enabled").GetBoolean());
        Assert.True(entry.GetProperty("hasCredential").GetBoolean());
        Assert.Equal(3, entry.GetProperty("revision").GetInt64());
    }

    private static Task<string> ReadVersionAsync(
        ResourceTestFixture fixture,
        Guid id,
        CancellationToken cancellationToken) =>
        fixture.ReadAsync<string>("""
            SELECT canonical_json || digest FROM execution.http_connection_versions
            WHERE org=@org AND project=@project AND version_id=@id
            """, id, cancellationToken);
}
