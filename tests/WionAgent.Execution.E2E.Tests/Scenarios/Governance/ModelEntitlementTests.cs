using System.Net;
using System.Net.Http.Json;
using WionAgent.Execution.Tests.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.Execution.E2E.Tests.Scenarios.Governance;

[Collection(ExecutionCollection.Name)]
public sealed class ModelEntitlementTests(ExecutionFixture fixture)
{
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
        await Status(api.Client.PutAsJsonAsync(endpoint, new
        {
            expectedRevision = 1,
            enabled = false
        }), HttpStatusCode.NoContent);
        await using var workers = await fixture.StartSharedPlatformAsync();
        var result = await TerminalAsync(api, path, run);
        Assert.NotEqual("completed", result.GetProperty("status").GetString());
        Assert.Equal(0, result.GetProperty("modelCalls").GetInt32());
        Assert.Equal(0m, result.GetProperty("spent").GetDecimal());
        Assert.Equal(0m, result.GetProperty("reserved").GetDecimal());
    }

    private static object Registration(decimal rate) => new { provider = "mock", inputUsdPerToken = rate, outputUsdPerToken = .000004m, cachedInputUsdPerToken = 0m };
    private static async Task<Guid> RegisterAsync(AuthoringHarness api, decimal rate) =>
        (await Body(api.Client.PostAsJsonAsync("v1/platform/model-versions", Registration(rate)))).GetProperty("id").GetGuid();

}
