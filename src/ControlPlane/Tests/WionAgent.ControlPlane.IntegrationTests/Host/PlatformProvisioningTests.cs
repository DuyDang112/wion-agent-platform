using System.Net.Http.Json;
using System.Net;
using WionAgent.ControlPlane.Tests.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Host;

public sealed class PlatformProvisioningTests(ControlHostFixture fixture) : IClassFixture<ControlHostFixture>
{
    [ControlHostFact]
    [Trait("Environment", "Testcontainers")]
    public async Task ProvisionPlatform_Rerun_PreservesRevokedMembership()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var cancellationToken = deadline.Token;
        await using var api = await fixture.OpenApiAsync();
        var path = fixture.ProjectPath;
        api.Authenticate("reader");
        await Status(api.Client.GetAsync(path, cancellationToken), HttpStatusCode.OK);

        api.Authenticate("platform-admin");
        await Status(api.Client.PutAsJsonAsync($"{path}/members", new
        {
            subject = "local:reader",
            role = (string?)null
        }, cancellationToken), HttpStatusCode.NoContent);

        await fixture.RunProvisioningAsync(cancellationToken);

        api.Authenticate("reader");
        await Status(api.Client.GetAsync(path, cancellationToken), HttpStatusCode.Forbidden);
        api.Authenticate("editor");
        await Status(api.Client.GetAsync(path, cancellationToken), HttpStatusCode.OK);
    }
}
