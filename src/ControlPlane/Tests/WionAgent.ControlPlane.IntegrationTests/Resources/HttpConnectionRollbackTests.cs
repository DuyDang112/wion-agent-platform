using System.Net.Http.Json;
using System.Net;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.ControlPlane.Tests.Resources.Fixtures;
using WionAgent.Persistence.Tests;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;
using static WionAgent.ControlPlane.Tests.Resources.Fixtures.ResourceTestFixture;

namespace WionAgent.ControlPlane.Tests.Resources;

[Collection(ControlPostgresCollection.Name)]
public sealed class HttpConnectionRollbackTests(PlatformTestPostgres postgres)
{
    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task PublishHttpConnection_ConflictingOperation_RollsBackNewOperationAndAudit()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        using var environment = new ResourceTestEnvironment();
        environment.Set("WION_TASK_HTTP_ORIGINS", Origin);
        await using var fixture = await StartAsync(postgres, ct);
        using var client = fixture.CreateClient();
        var first = Definition();
        var published = await fixture.PublishAsync(client, first, ct);
        var version = published.GetProperty("connectionVersionId").GetGuid();
        var original = first.Operations[0];
        var conflicting = first with
        {
            Operations =
            [
                original with { Name = "p4.additional" },
                original with { PathTemplate = "/replacement/{orderId}" }
            ]
        };
        await Status(client.PostAsJsonAsync(Project + "/connections", conflicting, ct), HttpStatusCode.Conflict);

        var count = await fixture.ReadAsync<long>("""
            SELECT count(*) FROM execution.http_operation_versions WHERE org=@org AND project=@project
                AND connection_version=@id
            """, version, ct);
        Assert.Equal(1, count);
        var audit = await Body(client.GetAsync(Project + "/audit", ct));
        Assert.Single(audit.EnumerateArray(), entry => entry.GetProperty("action").GetString() == "http.operation.published");
    }
}
