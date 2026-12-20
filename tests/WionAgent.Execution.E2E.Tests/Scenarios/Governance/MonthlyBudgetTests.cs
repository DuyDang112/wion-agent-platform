using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using Xunit;
using static WionAgent.Execution.E2E.Tests.Scenarios.Governance.GovernanceTestApi;

namespace WionAgent.Execution.E2E.Tests.Scenarios.Governance;

[Collection(ExecutionCollection.Name)]
public sealed class MonthlyBudgetTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task ConcurrentSiblingReservationsCannotOverspendAndRollupMatchesLedger()
    {
        await using var platform = await fixture.StartSharedPlatformAsync();
        var api = platform.Api;
        var org = Guid.NewGuid();
        var a = await CreateAsync(api, org, Guid.NewGuid());
        var b = await CreateAsync(api, org, Guid.NewGuid(), false);
        var now = DateTime.UtcNow;
        var month = new DateOnly(now.Year, now.Month, 1);
        var endpoint = $"v1/organizations/{org}/budget/monthly";
        var cap = new { month, limitUsd = .008m, expectedRevision = 0 };
        await Status(api.Client.PutAsJsonAsync(endpoint, cap), HttpStatusCode.NoContent);
        await Status(api.Client.PutAsJsonAsync(endpoint, cap), HttpStatusCode.Conflict);

        var da = await PublishAsync(api, a);
        var db = await PublishAsync(api, b);
        var run = Guid.NewGuid();
        await Task.WhenAll(Status(api.Client.PostAsJsonAsync(a + "/runs", Run(da, run)), HttpStatusCode.Accepted),
            Status(api.Client.PostAsJsonAsync(b + "/runs", Run(db, run)), HttpStatusCode.Accepted));
        var outcomes = await Task.WhenAll(TerminalAsync(api, a, run), TerminalAsync(api, b, run));
        Assert.All(outcomes, r => Assert.NotEqual("completed", r.GetProperty("status").GetString()));
        var spent = outcomes.Sum(r => r.GetProperty("spent").GetDecimal());
        Assert.Equal(.00184m, spent);
        var total = await api.Client.GetFromJsonAsync<JsonElement>(endpoint);
        Assert.Equal(spent, total.GetProperty("spentUsd").GetDecimal());
        Assert.Equal(0m, total.GetProperty("reservedUsd").GetDecimal());
        var projects = await Task.WhenAll(api.Client.GetFromJsonAsync<JsonElement>(a + "/finops/monthly"),
            api.Client.GetFromJsonAsync<JsonElement>(b + "/finops/monthly"));
        Assert.Equal(spent, projects.Sum(r => r.GetProperty("spentUsd").GetDecimal()));
        await Status(api.Client.PutAsJsonAsync(endpoint, cap with { expectedRevision = 1, limitUsd = 0m }), HttpStatusCode.Conflict);
        var allocation = await api.Client.GetFromJsonAsync<JsonElement>(endpoint + "/projects");
        Assert.Equal(2, allocation.GetArrayLength());
        Assert.Equal(spent, allocation.EnumerateArray().Sum(r => r.GetProperty("spentUsd").GetDecimal()));
        var ops = await api.Client.GetFromJsonAsync<JsonElement>(a + "/operations");
        Assert.Equal(0, ops.GetProperty("activeRuns").GetInt32());
        Assert.Equal(0, ops.GetProperty("pendingModelCalls").GetInt32());
        await Status(api.Client.GetAsync("readyz"), HttpStatusCode.OK);
        Assert.Contains("wionagent_operations_total", await api.Client.GetStringAsync("metrics"));
    }
}
