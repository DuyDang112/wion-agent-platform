using System.Net;
using System.Text.Json;
using WionAgent.ControlPlane.Tests.Definitions.Fixtures;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.Tests;
using Xunit;
using static WionAgent.ControlPlane.Tests.Definitions.Fixtures.DraftTestFixture;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Definitions;

[Collection(ControlPostgresCollection.Name)]
public sealed class DraftSearchTests(PlatformTestPostgres postgres)
{
    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task SearchDrafts_EqualSortKeys_ReturnsStablePages()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        await fixture.ExecuteOwnerAsync("""
            INSERT INTO control.drafts(org, project, id, kind, name, body, updated_at)
            SELECT @org, @project, ('00000000-0000-0000-0000-00000000000' || n)::uuid,
                'workflow', 'equal-sort', '{}', '2020-01-01T00:00:00Z'
            FROM generate_series(1, 4) n
            """, ct);
        var counter = new DraftReadCounter();
        await using var host = fixture.Intercept(counter);
        using var client = fixture.Client("editor", host);
        var route = fixture.Project + "/drafts?kind=workflow&limit=2";
        var first = await Body(client.GetAsync(route, ct));
        var second = await Body(client.GetAsync(route + "&offset=2", ct));
        var replay = await Body(client.GetAsync(route, ct));
        Assert.Equal(Ids(first), Ids(replay));
        Assert.Equal(Enumerable.Range(1, 4).Select(n => Guid.Parse($"00000000-0000-0000-0000-00000000000{n}")),
            Ids(first).Concat(Ids(second)));
        var foreign = await Body(client.GetAsync(ProjectPath(ControlTestDatabase.B) + "/drafts?kind=workflow", ct));
        Assert.Empty(foreign.EnumerateArray());
        await Status(client.GetAsync(route + "&offset=10001", ct), HttpStatusCode.UnprocessableEntity);
        Assert.Equal(4, counter.Count);
    }

    private static IEnumerable<Guid> Ids(JsonElement page) =>
        page.EnumerateArray().Select(draft => draft.GetProperty("id").GetGuid());
}
