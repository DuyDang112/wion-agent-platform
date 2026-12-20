using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using WionAgent.Runtime.Infrastructure;
using Xunit;
using static WionAgent.Execution.E2E.Tests.Scenarios.Governance.GovernanceTestApi;

namespace WionAgent.Execution.E2E.Tests.Scenarios.Governance;

[Collection(ExecutionCollection.Name)]
public sealed class ModelGovernanceTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task RegisteredPriceIsPinnedAndLiveDisableDoesNotBreakAdmissionReplay()
    {
        await using var platform = await fixture.StartSharedPlatformAsync();
        var api = platform.Api;
        var path = await CreateAsync(api, Guid.NewGuid(), Guid.NewGuid());
        var registration = new { provider = "mock", inputUsdPerToken = .000002m, outputUsdPerToken = .000004m, cachedInputUsdPerToken = 0m };
        var registered = await Body(api.Client.PostAsJsonAsync("v1/platform/model-versions", registration));
        var model = registered.GetProperty("id").GetGuid();
        await GrantAsync(api, path, model);
        await Status(api.Client.PostAsJsonAsync("v1/platform/model-versions", registration), HttpStatusCode.Conflict);
        var deployment = await PublishAsync(api, path, model);
        Assert.Equal(deployment, await PublishAsync(api, path, model));
        var run = Guid.NewGuid();
        var request = Run(deployment, run);
        await Status(api.Client.PostAsJsonAsync(path + "/runs", request), HttpStatusCode.Accepted);
        var result = await TerminalAsync(api, path, run);
        Assert.Equal("completed", result.GetProperty("status").GetString());
        Assert.Equal(3 * (120 * .000002m + 32 * .000004m), result.GetProperty("spent").GetDecimal());
        await Status(api.Client.PutAsJsonAsync(path + $"/model-entitlements/{model}", new { expectedRevision = 1, enabled = false }), HttpStatusCode.NoContent);
        await Status(api.Client.PostAsJsonAsync(path + "/runs", request), HttpStatusCode.Accepted);
        await Status(api.Client.PostAsJsonAsync(path + "/runs", Run(deployment, Guid.NewGuid())), HttpStatusCode.Forbidden);
    }

    [E2EFact]
    public async Task DisableRegisteredVersionAfterAdmissionBeforeDispatchDoesNotCharge()
    {
        await using var control = await fixture.StartSharedPlatformAsync(workers: false);
        var api = control.Api;
        var path = await CreateAsync(api, Guid.NewGuid(), Guid.NewGuid());
        var registration = new { provider = "mock", inputUsdPerToken = .000003m, outputUsdPerToken = .000005m, cachedInputUsdPerToken = 0m };
        var registered = await Body(api.Client.PostAsJsonAsync("v1/platform/model-versions", registration));
        var model = registered.GetProperty("id").GetGuid();
        await GrantAsync(api, path, model);
        var deployment = await PublishAsync(api, path, model);
        var run = Guid.NewGuid();
        await Status(api.Client.PostAsJsonAsync(path + "/runs", Run(deployment, run)), HttpStatusCode.Accepted);
        await Status(api.Client.PutAsJsonAsync(path + $"/model-entitlements/{model}", new { expectedRevision = 1, enabled = false }), HttpStatusCode.NoContent);
        await using var workers = await fixture.StartSharedPlatformAsync();
        var result = await TerminalAsync(api, path, run);
        Assert.NotEqual("completed", result.GetProperty("status").GetString());
        Assert.Equal(0, result.GetProperty("modelCalls").GetInt32());
        Assert.Equal(0m, result.GetProperty("spent").GetDecimal());
        Assert.Equal(0m, result.GetProperty("reserved").GetDecimal());
    }

    [E2EFact]
    public async Task CredentialsAreEncryptedScopedAndRevocationCannotFallback()
    {
        await using var platform = await fixture.StartSharedPlatformAsync(workers: false);
        var api = platform.Api;
        Guid org = Guid.NewGuid(), project = Guid.NewGuid();
        var path = await CreateAsync(api, org, project);
        var sibling = Guid.NewGuid();
        var other = await CreateAsync(api, org, sibling, false);
        var unrelatedOrg = Guid.NewGuid();
        await CreateAsync(api, unrelatedOrg, Guid.NewGuid());
        const string key = "test-only-openai-key-never-sent";
        string endpoint = $"v1/organizations/{org}/model-providers/openai";
        await Status(api.Client.PutAsJsonAsync(endpoint, new { expectedRevision = 0, enabled = true, apiKey = key }), HttpStatusCode.NoContent);
        Assert.DoesNotContain(key, await api.Client.GetStringAsync($"v1/organizations/{org}/model-providers"));
        await Status(api.Client.PutAsJsonAsync(path + "/governance/credentials/openai", new { expectedRevision = 0, apiKey = key }), HttpStatusCode.Gone);
        await Status(api.Client.PutAsJsonAsync(endpoint, new { expectedRevision = 0, enabled = true, apiKey = key }), HttpStatusCode.Conflict);
        using var vault = new ProviderCredentialVault(Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(fixture.Tenant.Key)), "test-provider");
        var reader = new OrganizationProviderCredentials(fixture.Tenant.Db, vault);
        var scope = new ProjectScope(org, project);
        Assert.Equal(key, (await reader.ReadAsync(scope, "openai", default)).ApiKey);
        Assert.Equal(key, (await reader.ReadAsync(new(org, sibling), "openai", default)).ApiKey);
        Assert.False((await reader.ReadAsync(new(unrelatedOrg, Guid.NewGuid()), "openai", default)).Enabled);
        using var wrongVault = new ProviderCredentialVault(Convert.ToBase64String(new byte[32]), "test-provider");
        var wrong = new OrganizationProviderCredentials(fixture.Tenant.Db, wrongVault);
        Assert.Null((await wrong.ReadAsync(scope, "openai", default)).ApiKey);
        await Status(api.Client.PutAsJsonAsync(path + "/members", new { subject = "local:editor", role = "admin" }), HttpStatusCode.NoContent);
        api.Authenticate("editor");
        await Status(api.Client.PutAsJsonAsync(endpoint, new { expectedRevision = 1, enabled = false }), HttpStatusCode.Forbidden);
        api.Authenticate("platform-admin");
        await Status(api.Client.PutAsJsonAsync(endpoint, new { expectedRevision = 1, enabled = false }), HttpStatusCode.NoContent);
        var revoked = await reader.ReadAsync(scope, "openai", default);
        Assert.False(revoked.Enabled);
        Assert.Null(revoked.ApiKey);
    }
}
