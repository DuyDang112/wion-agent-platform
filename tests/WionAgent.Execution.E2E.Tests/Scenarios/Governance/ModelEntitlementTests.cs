using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions.Execution;
using Xunit;
using static WionAgent.Execution.E2E.Tests.Scenarios.Governance.GovernanceTestApi;

namespace WionAgent.Execution.E2E.Tests.Scenarios.Governance;

[Collection(ExecutionCollection.Name)]
public sealed class ModelEntitlementTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task CatalogRequiresPlatformAdminAndChildrenCannotGrantAboveParent()
    {
        await using var platform = await fixture.StartSharedPlatformAsync(workers: false);
        var api = platform.Api;
        var org = Guid.NewGuid();
        var path = await CreateAsync(api, org, Guid.NewGuid());
        var sibling = await CreateAsync(api, org, Guid.NewGuid(), false);
        var outsider = await CreateAsync(api, Guid.NewGuid(), Guid.NewGuid());
        var orgPath = path.Split("/projects/")[0];
        var id = await RegisterAsync(api, .000006m);
        var grant = new { expectedRevision = 0, enabled = true };

        await Status(api.Client.PutAsJsonAsync(path + "/members", new { subject = "local:editor", role = "admin" }), HttpStatusCode.NoContent);
        api.Authenticate("editor");
        await Status(api.Client.GetAsync("v1/platform/model-versions"), HttpStatusCode.Forbidden);
        await Status(api.Client.PostAsJsonAsync("v1/platform/model-versions", Registration(.000007m)), HttpStatusCode.Forbidden);
        await Status(api.Client.PutAsJsonAsync(orgPath + $"/model-entitlements/{id}", grant), HttpStatusCode.Forbidden);
        await Status(api.Client.PutAsJsonAsync(path + $"/model-entitlements/{id}", grant), HttpStatusCode.Forbidden);
        await Status(api.Client.GetAsync(sibling + "/model-entitlements"), HttpStatusCode.Forbidden);
        api.Authenticate("platform-admin");

        await Status(api.Client.PutAsJsonAsync(orgPath + $"/model-entitlements/{id}", grant), HttpStatusCode.NoContent);
        await RejectPublishAsync(api, path, id);
        await Status(api.Client.PutAsJsonAsync(outsider + $"/model-entitlements/{id}", grant), HttpStatusCode.Forbidden);
        api.Authenticate("editor");
        await Status(api.Client.PutAsJsonAsync(path + $"/model-entitlements/{id}", grant), HttpStatusCode.NoContent);
        await PublishAsync(api, path, id); // project admin can publish entitled versions only
        api.Authenticate("platform-admin");
        await RejectPublishAsync(api, sibling, id);
        await RejectPublishAsync(api, outsider, id);
        var entitlements = await api.Client.GetFromJsonAsync<JsonElement>(path + "/model-entitlements");
        Assert.True(entitlements.EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == id).GetProperty("effectiveEnabled").GetBoolean());
    }

    [E2EFact]
    public async Task PlatformAndOrganizationRevocationCascadeWithoutChangingPinsOrSiblingEntitlements()
    {
        await using var platform = await fixture.StartSharedPlatformAsync(workers: false);
        var api = platform.Api;
        var a = await CreateAsync(api, Guid.NewGuid(), Guid.NewGuid());
        var b = await CreateAsync(api, Guid.NewGuid(), Guid.NewGuid());
        var id = await RegisterAsync(api, .000008m);
        await GrantAsync(api, a, id);
        await GrantAsync(api, b, id);
        var aDep = await PublishAsync(api, a, id);
        var bDep = await PublishAsync(api, b, id);
        var old = Run(aDep, Guid.NewGuid());
        await Status(api.Client.PostAsJsonAsync(a + "/runs", old), HttpStatusCode.Accepted);

        var aOrg = a.Split("/projects/")[0] + $"/model-entitlements/{id}";
        await Status(api.Client.PutAsJsonAsync(aOrg, new { expectedRevision = 1, enabled = false }), HttpStatusCode.NoContent);
        await Status(api.Client.PostAsJsonAsync(a + "/runs", old), HttpStatusCode.Accepted);
        await Status(api.Client.PostAsJsonAsync(a + "/runs", Run(aDep, Guid.NewGuid())), HttpStatusCode.Forbidden);
        await RejectPublishAsync(api, a, id);
        await Status(api.Client.PostAsJsonAsync(b + "/runs", Run(bDep, Guid.NewGuid())), HttpStatusCode.Accepted);
        await Status(api.Client.PutAsJsonAsync($"v1/platform/model-versions/{id}", new { expectedRevision = 1, enabled = false }), HttpStatusCode.NoContent);
        await Status(api.Client.PostAsJsonAsync(b + "/runs", Run(bDep, Guid.NewGuid())), HttpStatusCode.Forbidden);
        await RejectPublishAsync(api, b, id);
        await Status(api.Client.PutAsJsonAsync(aOrg, new { expectedRevision = 2, enabled = true }), HttpStatusCode.Forbidden);
        await Status(api.Client.PutAsJsonAsync($"v1/platform/model-versions/{id}", new { expectedRevision = 2, enabled = true }), HttpStatusCode.NoContent);
        Assert.Equal(bDep, await PublishAsync(api, b, id));
        await RejectPublishAsync(api, a, id);
        await Status(api.Client.PutAsJsonAsync(aOrg, new { expectedRevision = 2, enabled = true }), HttpStatusCode.NoContent);
        Assert.Equal(aDep, await PublishAsync(api, a, id));
    }

    [E2EFact]
    public async Task BuiltInRealRequiresExplicitGrantsAndProviderPolicy()
    {
        await using var platform = await fixture.StartSharedPlatformAsync(workers: false);
        var api = platform.Api;
        var path = await CreateAsync(api, Guid.NewGuid(), Guid.NewGuid());
        var real = DefaultExecutionProfile.RealModel;
        await RejectPublishAsync(api, path, real, "openai");
        await GrantAsync(api, path, real);
        await RejectPublishAsync(api, path, real, "openai"); // project provider policy still denies
        await Status(api.Client.PutAsJsonAsync(path + "/settings", new
        {
            revision = 1,
            admissionsEnabled = true,
            allowMock = true,
            allowOpenAi = true,
            defaultProvider = "openai",
            allowMutations = false,
            maxRunBudgetUsd = 1m,
            maxActiveRuns = 32
        }), HttpStatusCode.OK);
        var dep = await PublishForProviderAsync(api, path, real, "openai");
        await Status(api.Client.PutAsJsonAsync(path + $"/model-entitlements/{real}", new { expectedRevision = 1, enabled = false }), HttpStatusCode.NoContent);
        await RejectPublishAsync(api, path, real, "openai");
        await Status(api.Client.PostAsJsonAsync(path + "/runs", Run(dep, Guid.NewGuid())), HttpStatusCode.Forbidden);
    }

    [E2EFact]
    public async Task ConcurrentEntitlementCasHasOneWinnerAndBuiltInMockCannotBypass()
    {
        await using var platform = await fixture.StartSharedPlatformAsync(workers: false);
        var api = platform.Api;
        var path = await CreateAsync(api, Guid.NewGuid(), Guid.NewGuid());
        var id = DefaultExecutionProfile.Model;
        var dep = await PublishAsync(api, path);
        var endpoint = path + $"/model-entitlements/{id}";
        var results = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => api.Client.PutAsJsonAsync(endpoint,
            new { expectedRevision = 1, enabled = false })));
        try
        {
            Assert.Single(results, r => r.StatusCode == HttpStatusCode.NoContent);
            Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        }
        finally { foreach (var response in results) response.Dispose(); }
        await Status(api.Client.PostAsJsonAsync(path + "/runs", Run(dep, Guid.NewGuid())), HttpStatusCode.Forbidden);
        await RejectPublishAsync(api, path, id);
        await Status(api.Client.PutAsJsonAsync(endpoint, new { expectedRevision = 2, enabled = true }), HttpStatusCode.NoContent);
        Assert.Equal(dep, await PublishAsync(api, path));
    }

    [E2ETheory]
    [InlineData("organization", .000009)]
    [InlineData("platform", .000011)]
    public async Task ParentRevocationAfterAdmissionPreventsNewCharge(string tier, double rate)
    {
        await using var control = await fixture.StartSharedPlatformAsync(workers: false);
        var api = control.Api;
        var path = await CreateAsync(api, Guid.NewGuid(), Guid.NewGuid());
        var id = await RegisterAsync(api, (decimal)rate);
        await GrantAsync(api, path, id);
        var dep = await PublishAsync(api, path, id);
        var run = Guid.NewGuid();
        await Status(api.Client.PostAsJsonAsync(path + "/runs", Run(dep, run)), HttpStatusCode.Accepted);
        var endpoint = tier == "platform" ? $"v1/platform/model-versions/{id}" : path.Split("/projects/")[0] + $"/model-entitlements/{id}";
        await Status(api.Client.PutAsJsonAsync(endpoint, new { expectedRevision = 1, enabled = false }), HttpStatusCode.NoContent);
        await using var workers = await fixture.StartSharedPlatformAsync();
        var result = await TerminalAsync(api, path, run);
        Assert.NotEqual("completed", result.GetProperty("status").GetString());
        Assert.Equal(0, result.GetProperty("modelCalls").GetInt32());
        Assert.Equal(0m, result.GetProperty("spent").GetDecimal());
        Assert.Equal(0m, result.GetProperty("reserved").GetDecimal());
    }

    [E2EFact]
    public async Task InvalidCatalogRequestsAndUnknownGrantsFailClosedAndAuditIsScoped()
    {
        await using var platform = await fixture.StartSharedPlatformAsync(workers: false);
        var api = platform.Api;
        var path = await CreateAsync(api, Guid.NewGuid(), Guid.NewGuid());
        await Status(api.Client.PostAsJsonAsync("v1/platform/model-versions", new
        {
            provider = "unknown",
            inputUsdPerToken = .00001m,
            outputUsdPerToken = .00002m,
            cachedInputUsdPerToken = 0m
        }), HttpStatusCode.UnprocessableEntity);
        await Status(api.Client.PutAsJsonAsync(path + $"/model-entitlements/{Guid.NewGuid()}",
            new { expectedRevision = 0, enabled = true }), HttpStatusCode.Forbidden);
        var id = await RegisterAsync(api, .000012m);
        await Status(api.Client.PutAsJsonAsync($"v1/platform/model-versions/{id}", new { expectedRevision = 1, enabled = false }), HttpStatusCode.NoContent);
        var audit = await api.Client.GetFromJsonAsync<JsonElement>("v1/platform/model-versions/audit");
        var records = audit.EnumerateArray().Where(r => r.GetProperty("modelVersionId").GetGuid() == id).ToArray();
        Assert.Equal(2, records.Length);
        Assert.Equal("disabled", records[0].GetProperty("action").GetString());
        Assert.Equal(2, records[0].GetProperty("revision").GetInt64());
        api.Authenticate("reader");
        await Status(api.Client.GetAsync("v1/platform/model-versions/audit"), HttpStatusCode.Forbidden);
    }

    private static object Registration(decimal rate) => new { provider = "mock", inputUsdPerToken = rate, outputUsdPerToken = .000004m, cachedInputUsdPerToken = 0m };
    private static async Task<Guid> RegisterAsync(AuthoringHarness api, decimal rate) =>
        (await Body(api.Client.PostAsJsonAsync("v1/platform/model-versions", Registration(rate)))).GetProperty("id").GetGuid();

    private static async Task<Dictionary<string, JsonElement>> BundleAsync(AuthoringHarness api, string path, Guid id, string provider)
    {
        var bundle = await api.Client.GetFromJsonAsync<JsonElement>(path + "/catalog/examples/order-agent-collaboration");
        var body = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(bundle.GetRawText())!;
        body["modelVersionId"] = JsonSerializer.SerializeToElement(id);
        body["provider"] = JsonSerializer.SerializeToElement(provider);
        return body;
    }

    private static async Task RejectPublishAsync(AuthoringHarness api, string path, Guid id, string provider = "mock") =>
        await Status(api.Client.PostAsJsonAsync(path + "/workflows/publish", await BundleAsync(api, path, id, provider)), HttpStatusCode.UnprocessableEntity);

    private static async Task<Guid> PublishForProviderAsync(AuthoringHarness api, string path, Guid id, string provider) =>
        (await Body(api.Client.PostAsJsonAsync(path + "/workflows/publish", await BundleAsync(api, path, id, provider)))).GetProperty("deploymentId").GetGuid();
}
