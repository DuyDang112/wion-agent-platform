using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Execution.Tests.Infrastructure;
using WionAgent.Runtime.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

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
        var registration = new
        {
            provider = "mock",
            inputUsdPerToken = .000002m,
            outputUsdPerToken = .000004m,
            cachedInputUsdPerToken = 0m
        };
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
        await Status(api.Client.PutAsJsonAsync(path + $"/model-entitlements/{model}", new
        {
            expectedRevision = 1,
            enabled = false
        }), HttpStatusCode.NoContent);
        await Status(api.Client.PostAsJsonAsync(path + "/runs", request), HttpStatusCode.Accepted);
        await Status(api.Client.PostAsJsonAsync(path + "/runs", Run(deployment, Guid.NewGuid())), HttpStatusCode.Forbidden);
    }

    [E2EFact]
    public async Task DisableRegisteredVersionAfterAdmissionBeforeDispatchDoesNotCharge()
    {
        await using var control = await fixture.StartSharedPlatformAsync(workers: false);
        var api = control.Api;
        var path = await CreateAsync(api, Guid.NewGuid(), Guid.NewGuid());
        var registration = new
        {
            provider = "mock",
            inputUsdPerToken = .000003m,
            outputUsdPerToken = .000005m,
            cachedInputUsdPerToken = 0m
        };
        var registered = await Body(api.Client.PostAsJsonAsync("v1/platform/model-versions", registration));
        var model = registered.GetProperty("id").GetGuid();
        await GrantAsync(api, path, model);
        var deployment = await PublishAsync(api, path, model);
        var run = Guid.NewGuid();
        await Status(api.Client.PostAsJsonAsync(path + "/runs", Run(deployment, run)), HttpStatusCode.Accepted);
        await Status(api.Client.PutAsJsonAsync(path + $"/model-entitlements/{model}", new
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

}
