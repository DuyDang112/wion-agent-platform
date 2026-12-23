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
public sealed class ModelCatalogTests(PlatformTestPostgres postgres)
{
    private const string Catalog = "/v1/platform/model-versions";

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task CreateModelVersion_NewVersion_PreservesPinnedVersion()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        var observations = new ResourceTestObservations();
        await using var host = fixture.Instrument(observations);
        using var admin = fixture.CreateClient("platform-admin", host);
        using var reader = fixture.CreateClient("reader");
        await Status(reader.GetAsync(Catalog, ct), HttpStatusCode.Forbidden);
        var first = await RegisterAsync(admin, .000006m, ct);
        var firstId = first.GetProperty("id").GetGuid();
        var grant = new
        {
            expectedRevision = 0,
            enabled = true
        };
        await Status(admin.PutAsJsonAsync(Organization + $"/model-entitlements/{firstId}", grant, ct),
            HttpStatusCode.NoContent);
        await Status(admin.PutAsJsonAsync(Project + $"/model-entitlements/{firstId}", grant, ct),
            HttpStatusCode.NoContent);

        var example = await Body(admin.GetAsync(Project + "/catalog/examples/order-agent-collaboration", ct));
        var bundle = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(example.GetRawText())!;
        bundle["modelVersionId"] = JsonSerializer.SerializeToElement(firstId);
        var result = await Body(admin.PostAsJsonAsync(Project + "/workflows/publish", bundle, ct));
        var deployment = Project + $"/deployments/{result.GetProperty("deploymentId").GetGuid()}";
        var before = await reader.GetStringAsync(deployment, ct);
        var saved = await SnapshotAsync(fixture, firstId, ct);
        Assert.NotEmpty(saved);
        var later = await RegisterAsync(admin, .000007m, ct);
        Assert.NotEqual(firstId, later.GetProperty("id").GetGuid());
        Assert.NotEqual(first.GetProperty("price").GetProperty("priceVersionId").GetGuid(),
            later.GetProperty("price").GetProperty("priceVersionId").GetGuid());

        Assert.Equal(saved, await SnapshotAsync(fixture, firstId, ct));
        Assert.Equal(before, await reader.GetStringAsync(deployment, ct));
        var catalog = await observations.MeasureAsync(() => Body(admin.GetAsync(Catalog, ct)));
        Assert.Contains(catalog.EnumerateArray(), row => JsonElement.DeepEquals(first, row));
        Assert.Contains(catalog.EnumerateArray(), row => JsonElement.DeepEquals(later, row));
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task ListModels_RevokedEntitlement_ExcludesResourceFromEffectiveSet()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        var observations = new ResourceTestObservations();
        await using var host = fixture.Instrument(observations);
        using var admin = fixture.CreateClient("platform-admin", host);
        var registered = await RegisterAsync(admin, .000011m, ct);
        var id = registered.GetProperty("id").GetGuid();
        var grant = new
        {
            expectedRevision = 0,
            enabled = true
        };
        var orgGrant = Organization + $"/model-entitlements/{id}";
        await Status(admin.PutAsJsonAsync(orgGrant, grant, ct), HttpStatusCode.NoContent);
        await Status(admin.PutAsJsonAsync(Project + $"/model-entitlements/{id}", grant, ct), HttpStatusCode.NoContent);

        observations.ReadCommands.Clear();
        var before = await EffectiveAsync(admin, id, ct);
        Assert.True(before.GetProperty("enabled").GetBoolean());
        Assert.Equal(2, observations.ReadCommands.Count);

        await Status(admin.PutAsJsonAsync(orgGrant, new
        {
            expectedRevision = 1,
            enabled = false
        }, ct),
            HttpStatusCode.NoContent);
        var after = await EffectiveAsync(admin, id, ct);
        Assert.False(after.GetProperty("enabled").GetBoolean());
        Assert.Equal(before.GetProperty("priceVersionId").GetGuid(), after.GetProperty("priceVersionId").GetGuid());
    }

    private static Task<JsonElement> RegisterAsync(
        HttpClient client,
        decimal rate,
        CancellationToken cancellationToken) =>
        Body(client.PostAsJsonAsync(Catalog, new
        {
            provider = "mock",
            inputUsdPerToken = rate,
            outputUsdPerToken = .000004m,
            cachedInputUsdPerToken = 0m
        }, cancellationToken));

    private static async Task<JsonElement> EffectiveAsync(
        HttpClient client,
        Guid id,
        CancellationToken cancellationToken)
    {
        var models = await Body(client.GetAsync(Project + "/models", cancellationToken));
        return models.EnumerateArray().Single(row => row.GetProperty("modelVersionId").GetGuid() == id);
    }

    private static Task<string> SnapshotAsync(
        ResourceTestFixture fixture,
        Guid id,
        CancellationToken cancellationToken) =>
        fixture.ReadAsync<string>("""
            SELECT string_agg(p.canonical_json || p.digest, '' ORDER BY p.kind)
            FROM execution.published_versions p JOIN execution.platform_model_catalog m
                ON p.version_id IN (m.model_version, m.price_version)
            WHERE p.org=@org AND p.project=@project AND m.model_version=@id
            """, id, cancellationToken);
}
