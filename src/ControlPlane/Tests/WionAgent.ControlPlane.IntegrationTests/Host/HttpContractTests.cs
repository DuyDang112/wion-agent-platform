using Npgsql;
using System.Net.Http.Json;
using System.Net;
using System.Text.Json;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Workflow.Definitions;
using Xunit.Abstractions;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Host;

public sealed class HttpContractTests(
    ControlHostFixture fixture,
    ITestOutputHelper output) : IClassFixture<ControlHostFixture>
{
    [ControlHostFact]
    [Trait("Environment", "Testcontainers")]
    public async Task GetDraft_ExistingProject_ReturnsDocumentedPayload()
    {
        await using var api = await fixture.OpenApiAsync();
        var swagger = await Body(api.Client.GetAsync("swagger/v1/swagger.json"));
        var paths = swagger.GetProperty("paths").EnumerateObject().ToArray();
        var operations = paths.SelectMany(path => path.Value.EnumerateObject()
            .Where(operation => operation.Name is "get" or "post" or "put" or "delete" or "patch")
            .Select(operation => (Path: path.Name.TrimEnd('/'), Verb: operation.Name)))
            .ToArray();
        Assert.Equal(112, operations.Length);
        Assert.Equal(operations.Length, operations.Distinct().Count());
        Assert.Contains(("/v1/organizations/{org}/projects/{project}/drafts/{id}", "get"), operations);
        var id = await CreateAgentDraftAsync(api);
        var url = $"{fixture.ProjectPath}/drafts/{id}";

        api.Authenticate("reader");
        var detail = await Body(api.Client.GetAsync(url));
        Assert.Equal(new[] { "definition", "draft" }, PropertyNames(detail));
        var draft = detail.GetProperty("draft");
        Assert.Equal(new[] { "archived", "id", "kind", "name", "publishedDeployment",
            "publishedRevision", "revision", "updatedAt" }, PropertyNames(draft));
        Assert.Equal(id, draft.GetProperty("id").GetGuid());
        Assert.Equal("agent", draft.GetProperty("kind").GetString());
        Assert.Equal(1, draft.GetProperty("revision").GetInt64());
        Assert.False(draft.GetProperty("archived").GetBoolean());
        Assert.Equal(JsonValueKind.Null, draft.GetProperty("publishedRevision").ValueKind);
        Assert.Equal(draft.GetProperty("name").GetString(), detail.GetProperty("definition").GetProperty("name").GetString());
        output.WriteLine("OpenAPI: 112 unique operations. GET draft: 200, kind=agent, revision=1, archived=false.");
    }

    [ControlHostFact]
    [Trait("Environment", "Testcontainers")]
    public async Task GetDraft_ForeignProject_DeniesAccess()
    {
        await using var api = await fixture.OpenApiAsync();
        var id = await CreateAgentDraftAsync(api);
        var other = await CreateAsync(api, Guid.NewGuid(), Guid.NewGuid());

        var failure = await Body(api.Client.GetAsync($"{other}/drafts/{id}"), HttpStatusCode.NotFound);
        Assert.Equal("resource_not_found", failure.GetProperty("code").GetString());
        Assert.Equal("resource_not_found", failure.GetProperty("title").GetString());
        Assert.Equal(404, failure.GetProperty("status").GetInt32());
        Assert.False(failure.TryGetProperty("definition", out _));

        api.Authenticate("reader");
        await Status(api.Client.GetAsync($"{other}/drafts/{id}"), HttpStatusCode.Forbidden);
        output.WriteLine("GET foreign draft: 404/resource_not_found with access to the route's project, 403 without it.");
    }

    [ControlHostFact]
    [Trait("Environment", "Testcontainers")]
    public async Task Publish_ReferenceWorkflow_CapturesRuntimeContract()
    {
        JsonElement preview;
        JsonElement detail;
        Guid deploymentId;
        await using (var api = await fixture.OpenApiAsync())
        {
            var path = fixture.ProjectPath;
            api.Authenticate("editor");
            var definition = await api.Client.GetFromJsonAsync<JsonElement>($"{path}/catalog/examples/refund-parallel");
            preview = await Body(api.Client.PostAsJsonAsync($"{path}/workflows/validate", definition));
            api.Authenticate("publisher");
            var publication = await Body(api.Client.PostAsJsonAsync($"{path}/workflows/publish", definition));
            deploymentId = publication.GetProperty("deploymentId").GetGuid();
            detail = await Body(api.Client.GetAsync($"{path}/deployments/{deploymentId}"));
        }

        // Read with the execution role after the API process has stopped.
        await using var source = NpgsqlDataSource.Create(fixture.RuntimeConnection);
        var reader = new PublishedCatalog(source, new PublishedSnapshotCache());
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var read = await reader.ReadAsync(fixture.Scope, deploymentId, deadline.Token);
        Assert.True(read.IsSuccess, read.Error?.Code);

        var snapshot = read.Value;
        var manifest = snapshot.Manifest;
        var plan = Assert.IsType<CompiledWorkflowPlan>(manifest.Plan);
        var observed = detail.GetProperty("manifest");
        Assert.Equal("dag-v5", plan.CompilerVersion);
        Assert.Equal(plan.CompilerVersion, preview.GetProperty("compilerVersion").GetString());
        Assert.Equal(preview.GetProperty("workflowVersionId").GetGuid(), plan.WorkflowVersionId);
        Assert.Equal("wionagent.dynamic-workflow.v4", manifest.WorkflowType);
        Assert.Equal(deploymentId, manifest.DeploymentId);
        Assert.Equal(observed.GetProperty("ModelVersionId").GetGuid(), manifest.ModelVersionId);
        Assert.Equal(observed.GetProperty("PriceVersionId").GetGuid(), manifest.PriceVersionId);
        Assert.Equal(detail.GetProperty("deployment").GetProperty("digest").GetString(), snapshot.Digest);
        Assert.Equal(PublishedCatalog.Digest(PublishedCatalog.Encode(manifest)), snapshot.Digest);
        Assert.Equal("0e9767f817b13368fcfa917abe92bd8bb5276d5c0f19c81a385a7c804631bd88", snapshot.Digest);
        Assert.Equal(7, plan.Nodes.Length);
        output.WriteLine($"Publish: deployment={deploymentId}, plan=dag-v5, workflow={plan.WorkflowVersionId}, " +
            $"agent={manifest.AgentVersionId}, model={manifest.ModelVersionId}, tool={manifest.ToolVersionId}, " +
            $"policy={manifest.PolicyVersionId}, price={manifest.PriceVersionId}, queue={manifest.WorkflowQueue}, digest={snapshot.Digest}");
    }

    private async Task<Guid> CreateAgentDraftAsync(AuthoringHarness api)
    {
        api.Authenticate("editor");
        var path = fixture.ProjectPath;
        var definition = await api.Client.GetFromJsonAsync<JsonElement>($"{path}/catalog/examples/refund-parallel");
        var id = Guid.NewGuid();
        var created = await Body(api.Client.PutAsJsonAsync($"{path}/drafts/agents", new
        {
            id,
            expectedRevision = 0,
            definition = definition.GetProperty("agents")[0]
        }), HttpStatusCode.Created);
        Assert.Equal(id, created.GetProperty("id").GetGuid());
        Assert.Equal(1, created.GetProperty("revision").GetInt64());
        return id;
    }

    private static string[] PropertyNames(JsonElement element) =>
        element.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal).ToArray();
}
