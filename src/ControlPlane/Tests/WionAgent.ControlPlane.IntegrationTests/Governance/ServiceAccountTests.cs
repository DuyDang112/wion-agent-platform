using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net;
using System.Text.Json;
using WionAgent.ControlPlane.Tests.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Governance;

[Collection(ControlComposeCollection.Name)]
public sealed class ServiceAccountTests
{
    [ControlComposeFact]
    [Trait("Environment", "Compose")]
    public async Task UseServiceAccount_ScopedGrant_DeniesEscalationAndEnforcesRotationCas()
    {
        await using var api = ControlComposeFixture.OpenApi();
        var org = Guid.NewGuid();
        var a = await CreateAsync(api, org, Guid.NewGuid());
        var b = await CreateAsync(api, org, Guid.NewGuid(), false);
        Guid role = Guid.NewGuid(), account = Guid.NewGuid();
        var roleBody = new
        {
            name = "automation reader",
            permissions = new[] { "read" },
            expectedRevision = 0
        };
        await Status(api.Client.PutAsJsonAsync(a + $"/governance/roles/{role}", roleBody with
        {
            permissions = new[] { "project-admin" }
        }), HttpStatusCode.UnprocessableEntity);
        await Status(api.Client.PutAsJsonAsync(a + $"/governance/roles/{role}", roleBody), HttpStatusCode.OK);
        await Status(api.Client.PutAsJsonAsync(a + $"/governance/roles/{role}", roleBody), HttpStatusCode.Conflict);
        await Status(api.Client.PostAsJsonAsync(b + "/governance/service-accounts", new
        {
            id = account,
            name = "cross-project",
            roleId = role,
            lifetimeDays = 30
        }), HttpStatusCode.NotFound);
        var created = await Body(api.Client.PostAsJsonAsync(a + "/governance/service-accounts", new
        {
            id = account,
            name = "automation",
            roleId = role,
            lifetimeDays = 30
        }));
        string token = created.GetProperty("token").GetString()!;
        var list = await api.Client.GetStringAsync(a + "/governance/service-accounts");
        Assert.DoesNotContain(token, list);
        api.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await Status(api.Client.GetAsync(a + "/settings"), HttpStatusCode.OK);
        await Status(api.Client.GetAsync(b + "/settings"), HttpStatusCode.Unauthorized);
        await Status(api.Client.GetAsync("v1/organizations"), HttpStatusCode.Unauthorized);
        await Status(api.Client.GetAsync(a + "/governance/service-accounts"), HttpStatusCode.Forbidden);
        await Status(api.Client.PostAsJsonAsync(a + "/workflows/publish", new
        {
        }), HttpStatusCode.Forbidden);

        api.Authenticate("platform-admin");
        var rotate = new
        {
            expectedRevision = 1,
            lifetimeDays = 30
        };
        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            api.Client.PostAsJsonAsync(a + $"/governance/service-accounts/{account}/rotate", rotate)));
        var winner = Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        var rotated = await winner.Content.ReadFromJsonAsync<JsonElement>();
        foreach (var r in responses)
        {
            r.Dispose();
        }

        string updated = rotated.GetProperty("token").GetString()!;
        api.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await Status(api.Client.GetAsync(a + "/settings"), HttpStatusCode.Unauthorized);
        api.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", updated);
        await Status(api.Client.GetAsync(a + "/settings"), HttpStatusCode.OK);
        api.Authenticate("platform-admin");
        await Status(api.Client.PostAsJsonAsync(a + $"/governance/service-accounts/{account}/revoke", new
        {
            expectedRevision = 2,
            lifetimeDays = 0
        }), HttpStatusCode.OK);
        api.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", updated);
        await Status(api.Client.GetAsync(a + "/settings"), HttpStatusCode.Unauthorized);
    }

    [ControlComposeFact]
    [Trait("Environment", "Compose")]
    public async Task AuthenticateServiceAccount_ExpiredOrWrongSecret_IsDenied()
    {
        await using var api = ControlComposeFixture.OpenApi();
        Guid org = Guid.NewGuid(), project = Guid.NewGuid(), role = Guid.NewGuid(), account = Guid.NewGuid();
        var path = await CreateAsync(api, org, project);
        await Status(api.Client.PutAsJsonAsync(path + $"/governance/roles/{role}", new
        {
            name = "reader",
            permissions = new[] { "read" },
            expectedRevision = 0
        }), HttpStatusCode.OK);
        var created = await Body(api.Client.PostAsJsonAsync(path + "/governance/service-accounts", new
        {
            id = account,
            name = "expires",
            roleId = role,
            lifetimeDays = 1
        }));
        string token = created.GetProperty("token").GetString()!;
        string altered = token[..^1] + (token[^1] == '0' ? '1' : '0');
        api.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", altered);
        await Status(api.Client.GetAsync(path + "/settings"), HttpStatusCode.Unauthorized);
        await ControlComposeFixture.ExpireServiceAccountAsync(org, project, account);
        api.Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await Status(api.Client.GetAsync(path + "/settings"), HttpStatusCode.Unauthorized);
    }

    [ControlComposeFact]
    [Trait("Environment", "Compose")]
    public async Task AuthorizeHuman_CustomRole_UsesLiveGrantsAndDeniesAdministration()
    {
        await using var api = ControlComposeFixture.OpenApi();
        var path = await CreateAsync(api, Guid.NewGuid(), Guid.NewGuid());
        Guid role = Guid.NewGuid();
        var body = new
        {
            name = "read-only",
            expectedRevision = 0,
            permissions = new[] { "read" }
        };
        await Status(api.Client.PutAsJsonAsync(path + $"/governance/roles/{role}", body), HttpStatusCode.OK);
        await Status(api.Client.PutAsJsonAsync(path + "/governance/role-bindings", new
        {
            subject = "local:reader",
            roleId = role
        }), HttpStatusCode.NoContent);
        var bindings = await api.Client.GetFromJsonAsync<JsonElement>(path + "/governance/role-bindings");
        Assert.Single(bindings.EnumerateArray());
        var orgPath = path[..path.IndexOf("/projects/", StringComparison.Ordinal)];
        var audit = await api.Client.GetFromJsonAsync<JsonElement>(orgPath + "/audit");
        Assert.Contains(audit.EnumerateArray(), e => e.GetProperty("action").GetString() == "organization.created");
        api.Authenticate("reader");
        await Status(api.Client.GetAsync(orgPath + "/audit"), HttpStatusCode.Forbidden);
        await Status(api.Client.GetAsync(path + "/settings"), HttpStatusCode.OK);
        await Status(api.Client.GetAsync(path + "/members"), HttpStatusCode.Forbidden);
        api.Authenticate("platform-admin");
        await Status(api.Client.PutAsJsonAsync(path + $"/governance/roles/{role}", body with
        {
            expectedRevision = 1,
            permissions = new[] { "edit" }
        }), HttpStatusCode.OK);
        api.Authenticate("reader");
        await Status(api.Client.GetAsync(path + "/settings"), HttpStatusCode.Forbidden);
        api.Authenticate("platform-admin");
        await Status(api.Client.PutAsJsonAsync(path + "/governance/role-bindings", new
        {
            subject = "local:reader",
            roleId = (Guid?)null
        }), HttpStatusCode.NoContent);
        api.Authenticate("reader");
        await Status(api.Client.GetAsync(path + "/settings"), HttpStatusCode.Forbidden);
    }
}
