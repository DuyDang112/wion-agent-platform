using System.Net.Http.Json;
using System.Net;
using System.Text.Json;
using WionAgent.ControlPlane.Tests.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Host;

public sealed class ProjectScopeTests(ControlHostFixture fixture) : IClassFixture<ControlHostFixture>
{
    [ControlHostFact]
    [Trait("Environment", "Testcontainers")]
    public async Task GetDraft_LocalReader_RequiresExplicitProjectRoute()
    {
        await using var api = await fixture.OpenApiAsync();
        api.Authenticate("editor");
        var path = fixture.ProjectPath;
        var definition = await api.Client.GetFromJsonAsync<JsonElement>($"{path}/catalog/examples/refund-parallel");
        var id = Guid.NewGuid();
        await Status(api.Client.PutAsJsonAsync($"{path}/drafts/workflows", new
        {
            id,
            expectedRevision = 0,
            definition
        }), HttpStatusCode.Created);

        api.Authenticate("reader");
        var scoped = await Body(api.Client.GetAsync($"{path}/drafts/{id}"));
        Assert.Equal(id, scoped.GetProperty("draft").GetProperty("id").GetGuid());
        await Status(api.Client.GetAsync($"v1/drafts/{id}"), HttpStatusCode.NotFound);
    }
}
