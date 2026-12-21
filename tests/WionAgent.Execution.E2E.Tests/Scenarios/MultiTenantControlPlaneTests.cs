using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class MultiTenantControlPlaneTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task OneApiAndThreeSharedWorkersServeTwoOrganizationsWithSameProjectAndRunIds()
    {
        await using var platform = await fixture.StartSharedPlatformAsync();
        var api = platform.Api;
        var project = Guid.NewGuid();
        var a = await CreateAsync(api, Guid.NewGuid(), project);
        var b = await CreateAsync(api, Guid.NewGuid(), project);
        await Status(api.Client.PutAsJsonAsync(a + "/members", new { subject = "local:reader", role = "reader" }), HttpStatusCode.NoContent);
        var da = await PublishAsync(api, a);
        var db = await PublishAsync(api, b);
        var run = Guid.NewGuid();
        await AdmitAsync(api, a, da, run);
        await AdmitAsync(api, b, db, run);
        var results = await Task.WhenAll(TerminalAsync(api, a, run), TerminalAsync(api, b, run));
        Assert.All(results, r =>
        {
            Assert.Equal("completed", r.GetProperty("status").GetString());
            Assert.Equal(3, r.GetProperty("modelCalls").GetInt32());
            Assert.Equal(0.00552m, r.GetProperty("spent").GetDecimal());
        });
        api.Authenticate("reader");
        await Status(api.Client.GetAsync(a + "/runs/" + run), HttpStatusCode.OK);
        await Status(api.Client.GetAsync(b + "/runs/" + run), HttpStatusCode.Forbidden);
        await Status(api.Client.GetAsync(a + "/runs/" + run + "/output"), HttpStatusCode.Forbidden);
        api.Authenticate("platform-admin");
        await Status(api.Client.PutAsJsonAsync(a + "/members", new { subject = "local:reader", role = (string?)null }), HttpStatusCode.NoContent);
        api.Authenticate("reader");
        await Status(api.Client.GetAsync(a + "/runs/" + run), HttpStatusCode.Forbidden);
    }

    [E2EFact]
    public async Task ProjectAdminCannotAdministerSiblingOrRemoveLastOrganizationAdmin()
    {
        await using var platform = await fixture.StartSharedPlatformAsync(workers: false);
        var api = platform.Api;
        var org = Guid.NewGuid();
        var a = await CreateAsync(api, org, Guid.NewGuid());
        var b = await AddProjectAsync(api, org, Guid.NewGuid());
        await Status(api.Client.PutAsJsonAsync($"v1/organizations/{org}/members", new { subject = "local:platform-admin", role = (string?)null }), HttpStatusCode.Conflict);
        await Status(api.Client.PutAsJsonAsync(a + "/members", new { subject = "local:editor", role = "admin" }), HttpStatusCode.NoContent);
        api.Authenticate("editor");
        await Status(api.Client.GetAsync(a + "/members"), HttpStatusCode.OK);
        await Status(api.Client.GetAsync(b + "/members"), HttpStatusCode.Forbidden);
        await Status(api.Client.GetAsync($"v1/organizations/{org}/members"), HttpStatusCode.Forbidden);
        var projects = await api.Client.GetFromJsonAsync<JsonElement>($"v1/organizations/{org}/projects");
        Assert.Single(projects.EnumerateArray());
    }

    [E2EFact]
    public async Task SettingsCasProviderAllowlistAndConcurrentAdmissionAreEnforced()
    {
        await using var platform = await fixture.StartSharedPlatformAsync(workers: false);
        var api = platform.Api;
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
        await Status(api.Client.PutAsJsonAsync(p + "/settings", settings with { revision = 2, admissionsEnabled = false }), HttpStatusCode.OK);
        await Status(api.Client.PostAsJsonAsync(p + "/runs", winner), HttpStatusCode.Accepted);
        await Status(api.Client.PostAsJsonAsync(p + "/runs", requests[1] with { runId = Guid.NewGuid() }), HttpStatusCode.Forbidden);
        await Status(api.Client.PutAsJsonAsync(p + "/finops/budget", new { limitUsd = 2m, expectedLimitUsd = 5m }), HttpStatusCode.NoContent);
        await Status(api.Client.PutAsJsonAsync(p + "/finops/budget", new { limitUsd = 3m, expectedLimitUsd = 5m }), HttpStatusCode.Conflict);
    }

    [E2EFact]
    public async Task SharedOrganizationBudgetCannotBeExceededBySiblingProjects()
    {
        await using var platform = await fixture.StartSharedPlatformAsync();
        var api = platform.Api;
        var org = Guid.NewGuid();
        var a = await CreateAsync(api, org, Guid.NewGuid(), .01m);
        var b = await AddProjectAsync(api, org, Guid.NewGuid());
        var da = await PublishAsync(api, a);
        var db = await PublishAsync(api, b);
        var run = Guid.NewGuid();
        await AdmitAsync(api, a, da, run);
        var first = await TerminalAsync(api, a, run);
        // At least one call was settled, the next reservation may exceed the small org cap.
        var spent = first.GetProperty("spent").GetDecimal();
        Assert.True(spent > 0);
        await Status(api.Client.PutAsJsonAsync($"v1/organizations/{org}/budget", new { limitUsd = 0m, expectedLimitUsd = .01m }), HttpStatusCode.Conflict);
        await AdmitAsync(api, b, db, run);
        var second = await TerminalAsync(api, b, run);
        Assert.NotEqual("completed", second.GetProperty("status").GetString());
        var budget = await api.Client.GetFromJsonAsync<JsonElement>($"v1/organizations/{org}/budget");
        Assert.True(budget.GetProperty("spentUsd").GetDecimal() + budget.GetProperty("reservedUsd").GetDecimal() <= .01m);
    }

    [E2EFact]
    public async Task RevokingPinnedModelBeforeDispatchDeniesNewChargeWithoutRepublishing()
    {
        await using var control = await fixture.StartSharedPlatformAsync(workers: false);
        var api = control.Api;
        var path = await CreateAsync(api, Guid.NewGuid(), Guid.NewGuid());
        var deployment = await PublishAsync(api, path);
        var run = Guid.NewGuid();
        await AdmitAsync(api, path, deployment, run);
        await Status(api.Client.PutAsJsonAsync(path + "/settings",
            new
            {
                revision = 1,
                admissionsEnabled = true,
                allowMock = false,
                allowOpenAi = true,
                defaultProvider = "openai",
                allowMutations = false,
                maxRunBudgetUsd = 1m,
                maxActiveRuns = 32
            }), HttpStatusCode.OK);
        await Status(api.Client.PostAsJsonAsync(path + "/runs", new
        {
            runId = Guid.NewGuid(),
            deploymentId = deployment,
            budgetUsd = .05m,
            input = new { orderId = "ORD-1001" }
        }), HttpStatusCode.Forbidden);

        await using var workers = await fixture.StartSharedPlatformAsync();
        var outcome = await TerminalAsync(api, path, run);
        Assert.NotEqual("completed", outcome.GetProperty("status").GetString());
        Assert.Equal(0, outcome.GetProperty("modelCalls").GetInt32());
        Assert.Equal(0m, outcome.GetProperty("spent").GetDecimal());
    }

    [E2EFact]
    public async Task MutationRequiresProjectAllowlistAtPublicationAndAdmission()
    {
        await using var platform = await fixture.StartSharedPlatformAsync(workers: false);
        var api = platform.Api;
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
        await Status(api.Client.PutAsJsonAsync(path + "/settings", settings with { revision = 2, allowMutations = false }), HttpStatusCode.OK);
        await Status(api.Client.PostAsJsonAsync(path + "/runs", new
        {
            runId = Guid.NewGuid(),
            deploymentId = deployment,
            budgetUsd = 0m,
            input = new { orderId = "ORD-1001" }
        }), HttpStatusCode.Forbidden);
    }

    private static async Task<string> CreateAsync(AuthoringHarness api, Guid org, Guid project, decimal budget = 100m)
    {
        api.Authenticate("platform-admin");
        await Status(api.Client.PostAsJsonAsync("v1/organizations", new { id = org, name = "Organization", budgetUsd = budget }), HttpStatusCode.Created);
        return await AddProjectAsync(api, org, project);
    }

    private static async Task<string> AddProjectAsync(AuthoringHarness api, Guid org, Guid project)
    {
        await Status(api.Client.PostAsJsonAsync($"v1/organizations/{org}/projects", new { id = project, name = "Project", budgetUsd = 5m }), HttpStatusCode.Created);
        return $"v1/organizations/{org}/projects/{project}";
    }

    private static async Task<Guid> PublishAsync(AuthoringHarness api, string path)
    {
        var bundle = await api.Client.GetFromJsonAsync<JsonElement>(path + "/catalog/examples/order-agent-collaboration");
        using var response = await api.Client.PostAsJsonAsync(path + "/workflows/publish", bundle);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        return result.GetProperty("deploymentId").GetGuid();
    }

    private static Task AdmitAsync(AuthoringHarness api, string path, Guid deployment, Guid run) =>
        Status(api.Client.PostAsJsonAsync(path + "/runs", new { runId = run, deploymentId = deployment, budgetUsd = .05m, input = new { orderId = "ORD-1001" } }), HttpStatusCode.Accepted);

    private static async Task<JsonElement> TerminalAsync(AuthoringHarness api, string path, Guid run)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        while (!timeout.IsCancellationRequested)
        {
            var r = await api.Client.GetFromJsonAsync<JsonElement>(path + "/runs/" + run, timeout.Token);
            if (r.GetProperty("status").GetString() is not ("accepted" or "running" or "cancel_requested")) return r;
            await Task.Delay(400, timeout.Token);
        }
        throw new TimeoutException("Shared run did not terminate.");
    }

    private static async Task Status(Task<HttpResponseMessage> task, HttpStatusCode expected)
    {
        using var response = await task;
        Assert.True(response.StatusCode == expected, $"Expected {expected}; got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }
}
