using Npgsql;
using System.Net.Http.Json;
using System.Net;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Runtime.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Resources;

[Collection(ControlComposeCollection.Name)]
public sealed class ProviderCredentialTests
{
    [ControlComposeFact]
    [Trait("Environment", "Compose")]
    public async Task SetProviderCredential_ExplicitCredential_EncryptsAndDeniesFallbackAfterRevocation()
    {
        await using var api = ControlComposeFixture.OpenApi();
        Guid org = Guid.NewGuid(), project = Guid.NewGuid();
        var path = await CreateAsync(api, org, project);
        var sibling = Guid.NewGuid();
        await CreateAsync(api, org, sibling, false);
        var unrelatedOrg = Guid.NewGuid();
        await CreateAsync(api, unrelatedOrg, Guid.NewGuid());
        const string key = "test-only-openai-key-never-sent";
        string endpoint = $"v1/organizations/{org}/model-providers/openai";
        await Status(api.Client.PutAsJsonAsync(endpoint, new
        {
            expectedRevision = 0,
            enabled = true,
            apiKey = key
        }), HttpStatusCode.NoContent);
        Assert.DoesNotContain(key, await api.Client.GetStringAsync($"v1/organizations/{org}/model-providers"));
        await Status(api.Client.PutAsJsonAsync(path + "/governance/credentials/openai", new
        {
            expectedRevision = 0,
            apiKey = key
        }), HttpStatusCode.NotFound);
        await Status(api.Client.PutAsJsonAsync(endpoint, new
        {
            expectedRevision = 0,
            enabled = true,
            apiKey = key
        }), HttpStatusCode.Conflict);
        var keyId = ControlComposeFixture.Required("WION_CREDENTIAL_KEY_ID");
        var vaultKey = ControlComposeFixture.Required("WION_CREDENTIAL_KEY_BASE64");
        using var vault = new ProviderCredentialVault(vaultKey, keyId);
        await using var db = NpgsqlDataSource.Create(ControlComposeFixture.Required("WION_TEST_CONNECTION"));
        var reader = new OrganizationProviderCredentials(db, vault);
        var scope = new ProjectScope(org, project);
        Assert.Equal(key, (await reader.ReadAsync(scope, "openai", default)).ApiKey);
        Assert.Equal(key, (await reader.ReadAsync(new(org, sibling), "openai", default)).ApiKey);
        Assert.False((await reader.ReadAsync(new(unrelatedOrg, Guid.NewGuid()), "openai", default)).Enabled);
        using var wrongVault = new ProviderCredentialVault(Convert.ToBase64String(new byte[32]), keyId);
        var wrong = new OrganizationProviderCredentials(db, wrongVault);
        Assert.Null((await wrong.ReadAsync(scope, "openai", default)).ApiKey);
        await Status(api.Client.PutAsJsonAsync(path + "/members", new
        {
            subject = "local:editor",
            role = "admin"
        }), HttpStatusCode.NoContent);
        api.Authenticate("editor");
        await Status(api.Client.PutAsJsonAsync(endpoint, new
        {
            expectedRevision = 1,
            enabled = false
        }), HttpStatusCode.Forbidden);
        api.Authenticate("platform-admin");
        await Status(api.Client.PutAsJsonAsync(endpoint, new
        {
            expectedRevision = 1,
            enabled = false
        }), HttpStatusCode.NoContent);
        var revoked = await reader.ReadAsync(scope, "openai", default);
        Assert.False(revoked.Enabled);
        Assert.Null(revoked.ApiKey);
    }
}
