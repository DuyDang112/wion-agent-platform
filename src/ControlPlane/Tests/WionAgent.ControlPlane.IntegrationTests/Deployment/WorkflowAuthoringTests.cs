using System.Net.Http.Json;
using System.Net;
using System.Text.Json.Nodes;
using System.Text;
using WionAgent.ControlPlane.Tests.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Deployment;

[Collection(ControlComposeCollection.Name)]
public sealed class WorkflowAuthoringTests
{
    [ControlComposeFact]
    [Trait("Environment", "Compose")]
    public async Task PublishWorkflow_ValidatedDefinition_UsesSameExactWorkflowVersion()
    {
        await using var api = ControlComposeFixture.OpenApi();
        var path = ControlComposeFixture.SeedProject;
        await Status(api.Client.PostAsJsonAsync(path + "/workflows/validate", new
        {
        }), HttpStatusCode.Unauthorized);

        api.Authenticate("editor");
        var request = await api.Client.GetFromJsonAsync<JsonNode>(path + "/catalog/examples/refund-parallel");
        Assert.NotNull(request);
        var preview = await Body(api.Client.PostAsJsonAsync(path + "/workflows/validate", request));
        var workflowVersion = preview.GetProperty("workflowVersionId").GetGuid();
        Assert.Equal("dag-v5", preview.GetProperty("compilerVersion").GetString());
        Assert.Equal(7, preview.GetProperty("nodes").GetInt32());

        api.Authenticate("publisher");
        var publication = await Body(api.Client.PostAsJsonAsync(path + "/workflows/publish", request));
        var deployment = publication.GetProperty("deploymentId").GetGuid();
        var detail = await api.Client.GetFromJsonAsync<JsonNode>($"{path}/deployments/{deployment}");
        Assert.Equal(workflowVersion, detail!["manifest"]!["Plan"]!["WorkflowVersionId"]!.GetValue<Guid>());
        var retry = await Body(api.Client.PostAsJsonAsync(path + "/workflows/publish", request));
        Assert.Equal(deployment, retry.GetProperty("deploymentId").GetGuid());

        api.Authenticate("editor");
        request["workflow"]!["entrypoint"] = "missing";
        await Status(api.Client.PostAsJsonAsync(path + "/workflows/validate", request), HttpStatusCode.UnprocessableEntity);
        using var malformed = new StringContent("""{"workflow":null,"workflow":null}""", Encoding.UTF8, "application/json");
        await Status(api.Client.PostAsync(path + "/workflows/validate", malformed), HttpStatusCode.BadRequest);
    }
}
