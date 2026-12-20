using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Scenarios.Governance;

internal static class GovernanceTestApi
{
    internal static async Task<string> CreateAsync(AuthoringHarness api, Guid org, Guid project, bool createOrg = true)
    {
        api.Authenticate("platform-admin");
        if (createOrg) await Status(api.Client.PostAsJsonAsync("v1/organizations", new { id = org, name = "Governance test", budgetUsd = 100m }), HttpStatusCode.Created);
        await Status(api.Client.PostAsJsonAsync($"v1/organizations/{org}/projects", new { id = project, name = "Project", budgetUsd = 5m }), HttpStatusCode.Created);
        return $"v1/organizations/{org}/projects/{project}";
    }

    internal static async Task Status(Task<HttpResponseMessage> task, HttpStatusCode expected)
    {
        using var response = await task;
        Assert.True(response.StatusCode == expected, $"Expected {expected}; got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
    }

    internal static async Task<JsonElement> Body(Task<HttpResponseMessage> task, HttpStatusCode expected = HttpStatusCode.OK)
    {
        using var response = await task;
        Assert.True(response.StatusCode == expected, $"Expected {expected}; got {response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    internal static async Task GrantAsync(AuthoringHarness api, string path, Guid model)
    {
        var grant = new { expectedRevision = 0, enabled = true };
        await Status(api.Client.PutAsJsonAsync(path.Split("/projects/")[0] + $"/model-entitlements/{model}", grant), HttpStatusCode.NoContent);
        await Status(api.Client.PutAsJsonAsync(path + $"/model-entitlements/{model}", grant), HttpStatusCode.NoContent);
    }

    internal static async Task<Guid> PublishAsync(AuthoringHarness api, string path, Guid? model = null)
    {
        var bundle = await api.Client.GetFromJsonAsync<JsonElement>(path + "/catalog/examples/order-agent-collaboration");
        var body = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(bundle.GetRawText())!;
        if (model is { } id) body["modelVersionId"] = JsonSerializer.SerializeToElement(id);
        return (await Body(api.Client.PostAsJsonAsync(path + "/workflows/publish", body))).GetProperty("deploymentId").GetGuid();
    }

    internal static object Run(Guid deployment, Guid run) => new { runId = run, deploymentId = deployment, budgetUsd = .05m, input = new { orderId = "ORD-1001" } };

    internal static async Task<JsonElement> TerminalAsync(AuthoringHarness api, string path, Guid run)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        while (!deadline.IsCancellationRequested)
        {
            var r = await api.Client.GetFromJsonAsync<JsonElement>(path + "/runs/" + run, deadline.Token);
            if (r.GetProperty("status").GetString() is not ("accepted" or "running" or "cancel_requested")) return r;
            await Task.Delay(250, deadline.Token);
        }
        throw new TimeoutException("Run did not terminate.");
    }
}
