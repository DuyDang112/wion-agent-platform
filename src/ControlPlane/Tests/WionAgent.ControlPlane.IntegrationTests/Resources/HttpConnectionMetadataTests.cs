using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.Tests;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;
using static WionAgent.ControlPlane.Tests.Resources.Fixtures.ResourceTestFixture;

namespace WionAgent.ControlPlane.Tests.Resources;

[Collection(ControlPostgresCollection.Name)]
public sealed class HttpConnectionMetadataTests(PlatformTestPostgres postgres)
{
    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task ReadVersions_AsReader_ReturnsBoundedExactPinsAndRedactedCredential()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        using var environment = HttpEnvironment();
        await using var fixture = await StartAsync(postgres, ct);
        using var admin = fixture.CreateClient();
        using var reader = fixture.CreateClient("reader");
        var first = await fixture.PublishAsync(admin, Definition(), ct);
        var second = await fixture.PublishAsync(admin, Definition(2) with
        {
            Operations = []
        }, ct);
        var id = first.GetProperty("connectionId").GetGuid();
        var firstVersion = first.GetProperty("connectionVersionId").GetGuid();
        var secondVersion = second.GetProperty("connectionVersionId").GetGuid();
        var path = Project + $"/connections/{id}";
        var extra = Definition().Operations[0] with
        {
            Version = 2
        };
        var operation = await Body(admin.PostAsJsonAsync(
            path + "/operations/publish",
            new
            {
                connectionVersionId = firstVersion,
                operation = extra
            },
            ct));

        await AssertResponseAsync(admin.PutAsJsonAsync(
            path + "/credential",
            new
            {
                connectionVersionId = firstVersion,
                expectedRevision = 1,
                secret = Canary
            },
            ct), HttpStatusCode.OK, Canary);

        var latest = await Body(reader.GetAsync(path + "/versions?limit=1", ct));
        Assert.Equal(firstVersion, latest.GetProperty("credentialVersionId").GetGuid());
        Assert.True(latest.GetProperty("hasMore").GetBoolean());
        var connection = latest.GetProperty("connection");
        Assert.True(connection.GetProperty("hasCredential").GetBoolean());
        Assert.Equal(2, connection.GetProperty("revision").GetInt64());
        Assert.Equal(secondVersion, Version(latest).GetProperty("versionId").GetGuid());
        Assert.DoesNotContain(Canary, latest.GetRawText());
        Assert.Equal(4, latest.EnumerateObject().Count());
        Assert.Equal(5, connection.EnumerateObject().Count());

        var previous = await Body(reader.GetAsync(path + "/versions?offset=1&limit=1", ct));
        Assert.False(previous.GetProperty("hasMore").GetBoolean());
        var old = Version(previous);
        Assert.Equal(firstVersion, old.GetProperty("versionId").GetGuid());
        Assert.Equal(first.GetProperty("digest").GetString(), old.GetProperty("digest").GetString());
        Assert.Equal(Origin, old.GetProperty("origin").GetString());
        Assert.Equal("bearer", old.GetProperty("authenticationType").GetString());

        await AssertOperationsAsync(reader, path, firstVersion, secondVersion, operation, ct);
        await AssertScopeAsync(admin, reader, id, firstVersion, ct);
    }

    private static JsonElement Version(JsonElement page) =>
        Assert.Single(page.GetProperty("versions").EnumerateArray());

    private static async Task AssertOperationsAsync(
        HttpClient reader,
        string path,
        Guid first,
        Guid second,
        JsonElement operation,
        CancellationToken cancellationToken)
    {
        var operations = await Body(reader.GetAsync(path + $"/versions/{first}/operations?limit=1", cancellationToken));
        var newest = Assert.Single(operations.GetProperty("operations").EnumerateArray());
        Assert.Equal(2, newest.GetProperty("version").GetInt32());
        Assert.Equal(operation.GetProperty("versionId").GetGuid(), newest.GetProperty("versionId").GetGuid());
        Assert.Equal(operation.GetProperty("digest").GetString(), newest.GetProperty("digest").GetString());
        Assert.True(operations.GetProperty("hasMore").GetBoolean());
        var empty = await Body(reader.GetAsync(path + $"/versions/{second}/operations", cancellationToken));
        Assert.Empty(empty.GetProperty("operations").EnumerateArray());
    }

    private static async Task AssertScopeAsync(
        HttpClient admin,
        HttpClient reader,
        Guid id,
        Guid first,
        CancellationToken cancellationToken)
    {
        var foreign = Sibling + $"/connections/{id}";
        await Status(admin.GetAsync(foreign + "/versions", cancellationToken), HttpStatusCode.NotFound);
        await Status(
            admin.GetAsync(foreign + $"/versions/{first}/operations", cancellationToken),
            HttpStatusCode.NotFound);
        await Status(reader.GetAsync(foreign + "/versions", cancellationToken), HttpStatusCode.Forbidden);
        var path = Project + $"/connections/{id}/versions";
        await Status(reader.GetAsync(path + "?limit=101", cancellationToken), HttpStatusCode.UnprocessableEntity);
        await Status(
            reader.GetAsync(path + $"/{first}/operations?offset=-1", cancellationToken),
            HttpStatusCode.UnprocessableEntity);
        await Status(
            reader.GetAsync(Project + $"/connections/{Guid.NewGuid()}/versions/{first}/operations", cancellationToken),
            HttpStatusCode.NotFound);
    }
}
