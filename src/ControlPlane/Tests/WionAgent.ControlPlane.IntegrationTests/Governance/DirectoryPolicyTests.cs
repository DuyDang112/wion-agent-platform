using System.Net.Http.Json;
using System.Net;
using System.Text.Json;
using WionAgent.ControlPlane.Tests.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Governance;

[Collection(ControlComposeCollection.Name)]
public sealed class DirectoryPolicyTests
{
    [ControlComposeFact]
    [Trait("Environment", "Compose")]
    public async Task SetMembership_ProjectAdminOrLastOrgAdmin_RejectsInvalidChange()
    {
        await using var api = ControlComposeFixture.OpenApi();
        var org = Guid.NewGuid();
        var a = await CreateAsync(api, org, Guid.NewGuid());
        var b = await CreateAsync(api, org, Guid.NewGuid(), createOrg: false);
        await Status(api.Client.PutAsJsonAsync($"v1/organizations/{org}/members", new
        {
            subject = "local:platform-admin",
            role = (string?)null
        }), HttpStatusCode.Conflict);
        await Status(api.Client.PutAsJsonAsync(a + "/members", new
        {
            subject = "local:editor",
            role = "admin"
        }), HttpStatusCode.NoContent);
        api.Authenticate("editor");
        await Status(api.Client.GetAsync(a + "/members"), HttpStatusCode.OK);
        await Status(api.Client.GetAsync(b + "/members"), HttpStatusCode.Forbidden);
        await Status(api.Client.GetAsync($"v1/organizations/{org}/members"), HttpStatusCode.Forbidden);
        var projects = await api.Client.GetFromJsonAsync<JsonElement>($"v1/organizations/{org}/projects");
        Assert.Single(projects.EnumerateArray());
    }

    [ControlComposeFact]
    [Trait("Environment", "Compose")]
    public async Task SetProjectSettings_ConcurrentAdmission_EnforcesRevisionAndLivePolicy()
    {
        await using var api = ControlComposeFixture.OpenApi();
        var p = await CreateAsync(api, Guid.NewGuid(), Guid.NewGuid());
        var models = await api.Client.GetFromJsonAsync<JsonElement>(p + "/models");
        Assert.Equal(2, models.GetArrayLength());
        Assert.False(models[1].GetProperty("enabled").GetBoolean());
        var bundle = await api.Client.GetFromJsonAsync<JsonElement>(p + "/catalog/examples/order-agent-collaboration");
        var real = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(bundle.GetRawText())!;
        real["provider"] = JsonSerializer.SerializeToElement("openai");
        await Status(api.Client.PostAsJsonAsync(p + "/workflows/publish", real), HttpStatusCode.UnprocessableEntity);
        var deployment = await PublishAsync(api, p);
        var settings = new
        {
            revision = 1,
            admissionsEnabled = true,
            allowMock = true,
            allowOpenAi = false,
            defaultProvider = "mock",
            allowMutations = false,
            maxRunBudgetUsd = 1m,
            maxActiveRuns = 1
        };
        await Status(api.Client.PutAsJsonAsync(p + "/settings", settings), HttpStatusCode.OK);
        await Status(api.Client.PutAsJsonAsync(p + "/settings", settings), HttpStatusCode.Conflict);
        var requests = Enumerable.Range(0, 2).Select(_ => new { runId = Guid.NewGuid(), deploymentId = deployment, budgetUsd = .05m, input = new { orderId = "ORD-1001" } }).ToArray();
        var responses = await Task.WhenAll(requests.Select(r => api.Client.PostAsJsonAsync(p + "/runs", r)));
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Accepted);
        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.Conflict);
        var winner = requests[Array.FindIndex(responses, r => r.StatusCode == HttpStatusCode.Accepted)];
        await Status(api.Client.PutAsJsonAsync(p + "/settings", settings with
        {
            revision = 2,
            admissionsEnabled = false
        }), HttpStatusCode.OK);
        await Status(api.Client.PostAsJsonAsync(p + "/runs", winner), HttpStatusCode.Accepted);
        await Status(api.Client.PostAsJsonAsync(p + "/runs", requests[1] with
        {
            runId = Guid.NewGuid()
        }), HttpStatusCode.Forbidden);
        await Status(api.Client.PutAsJsonAsync(p + "/finops/budget", new
        {
            limitUsd = 2m,
            expectedLimitUsd = 5m
        }), HttpStatusCode.NoContent);
        await Status(api.Client.PutAsJsonAsync(p + "/finops/budget", new
        {
            limitUsd = 3m,
            expectedLimitUsd = 5m
        }), HttpStatusCode.Conflict);
    }

    [ControlComposeFact]
    [Trait("Environment", "Compose")]
    public async Task CheckMutation_ProjectPolicyRequiresOptIn_DeniesPublishAndAdmission()
    {
        await using var api = ControlComposeFixture.OpenApi();
        var path = await CreateAsync(api, Guid.NewGuid(), Guid.NewGuid());
        var bundle = await api.Client.GetFromJsonAsync<JsonElement>(path + "/catalog/examples/order-approval-mutation");
        await Status(api.Client.PostAsJsonAsync(path + "/workflows/publish", bundle), HttpStatusCode.UnprocessableEntity);
        var settings = new
        {
            revision = 1,
            admissionsEnabled = true,
            allowMock = true,
            allowOpenAi = false,
            defaultProvider = "mock",
            allowMutations = true,
            maxRunBudgetUsd = 1m,
            maxActiveRuns = 32
        };
        await Status(api.Client.PutAsJsonAsync(path + "/settings", settings), HttpStatusCode.OK);
        using var published = await api.Client.PostAsJsonAsync(path + "/workflows/publish", bundle);
        Assert.True(published.IsSuccessStatusCode, await published.Content.ReadAsStringAsync());
        var deployment = (await published.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deploymentId").GetGuid();
        await Status(api.Client.PutAsJsonAsync(path + "/settings", settings with
        {
            revision = 2,
            allowMutations = false
        }), HttpStatusCode.OK);
        await Status(api.Client.PostAsJsonAsync(path + "/runs", new
        {
            runId = Guid.NewGuid(),
            deploymentId = deployment,
            budgetUsd = 0m,
            input = new
            {
                orderId = "ORD-1001"
            }
        }), HttpStatusCode.Forbidden);
    }
}
