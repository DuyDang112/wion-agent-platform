using WionAgent.Execution.E2E.Tests.Infrastructure;
using Xunit;
using static WionAgent.Execution.E2E.Tests.Scenarios.Governance.GovernanceTestApi;

namespace WionAgent.Execution.E2E.Tests.Scenarios.Governance;

[Collection(ExecutionCollection.Name)]
public sealed class WorkerTopologyTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task DiscoveryShardsAreDisjointAndMismatchFailsClosed()
    {
        await using var platform = await fixture.StartSharedPlatformAsync(workers: false);
        var org = Guid.NewGuid();
        await CreateAsync(platform.Api, org, Guid.NewGuid());
        await CreateAsync(platform.Api, org, Guid.NewGuid(), false);
        await fixture.AssertShardPartitionAsync();
    }
}
