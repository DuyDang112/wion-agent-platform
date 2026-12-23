using Npgsql;
using System.Net;
using WionAgent.ControlPlane.Tests.Deployment.Fixtures;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.Tests;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Workflow.Definitions;
using Xunit;
using static WionAgent.ControlPlane.Tests.Deployment.Fixtures.PublicationFixture;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Deployment;

[Collection(ControlPostgresCollection.Name)]
public sealed class PublishedManifestTests(PlatformTestPostgres postgres)
{
    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task Publish_ValidWorkflow_RuntimeReadsExactPins()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        using var admin = fixture.Client();
        var model = await RegisterModelAsync(admin, .000031m, ct);
        var modelId = model.GetProperty("id").GetGuid();
        var priceId = model.GetProperty("price").GetProperty("priceVersionId").GetGuid();
        var draft = await fixture.CreateDraftAsync(admin, modelId, ct);
        var legacy = await fixture.PublishWithRuntimeWriterAsync(draft, ct);
        var result = await Body(PublishAsync(admin, draft, ct));
        var deployment = result.GetProperty("deploymentId").GetGuid();
        var original = await ReadReleaseAsync(fixture, deployment, ct);

        var later = await RegisterModelAsync(admin, .000032m, ct);
        Assert.NotEqual(modelId, later.GetProperty("id").GetGuid());
        await PutDraftAsync(admin, "agents", draft.AgentId, 1,
            draft.Agent with
            {
                Instruction = "Updated but unpublished review."
            }, HttpStatusCode.OK, ct);
        await PutDraftAsync(admin, "workflows", draft.Id, 1,
            draft.Bundle with
            {
                Workflow = draft.Bundle.Workflow! with
                {
                    Version = 9
                }
            }, HttpStatusCode.OK, ct);
        Assert.Equal(original, await ReadReleaseAsync(fixture, deployment, ct));

        await fixture.DisposeAsync();
        await using var runtime = fixture.Runtime();
        var reader = new PublishedCatalog(runtime, new PublishedSnapshotCache());
        var previous = await reader.ReadAsync(Scope, legacy, ct);
        Assert.True(previous.IsSuccess);
        Assert.Equal("p6-legacy-writer", previous.Value.Manifest.Plan!.Name);
        var published = await reader.ReadAsync(Scope, deployment, ct);
        Assert.True(published.IsSuccess);
        AssertPins(published.Value, draft, modelId, priceId, original);
    }

    private static void AssertPins(
        PublishedExecutionSnapshot snapshot,
        PublicationDraft draft,
        Guid modelId,
        Guid priceId,
        (string Bytes, string Digest) stored)
    {
        var manifest = snapshot.Manifest;
        var plan = Assert.IsType<CompiledWorkflowPlan>(manifest.Plan);
        Assert.Equal("dag-v5", plan.CompilerVersion);
        Assert.Equal(8, plan.Version);
        Assert.Equal(DynamicExecution.WorkflowType, manifest.WorkflowType);
        Assert.Equal(ExecutionTopology.Queue(Scope, ExecutionTopology.WorkflowQueue), manifest.WorkflowQueue);
        var review = Assert.Single(plan.Nodes, node => node.Id == "review");
        var agent = DefinitionContent.Pin(draft.Agent);
        Assert.Equal(agent.Id, review.CapabilityVersionId);
        Assert.Equal(agent.Digest, review.CapabilityDigest);
        Assert.Equal(modelId, manifest.ModelVersionId);
        Assert.Equal(priceId, manifest.PriceVersionId);
        var step = Assert.Single(snapshot.StepModels).Value;
        Assert.Equal((modelId, manifest.ModelDigest, priceId, manifest.PriceDigest),
            (step.Pin.ModelVersionId, step.Pin.ModelDigest, step.Pin.PriceVersionId, step.Pin.PriceDigest));
        Assert.Equal(PublishedCatalog.Digest(PublishedCatalog.Encode(snapshot.Model)), manifest.ModelDigest);
        Assert.Equal(PublishedCatalog.Digest(PublishedCatalog.Encode(snapshot.Price)), manifest.PriceDigest);
        Assert.Equal(PublishedCatalog.Digest(PublishedCatalog.Encode(snapshot.Policy)), manifest.PolicyDigest);
        Assert.Equal(PublishedCatalog.Digest(PublishedCatalog.Encode(snapshot.Agent)), manifest.AgentDigest);
        Assert.Equal(PublishedCatalog.Digest(PublishedCatalog.Encode(snapshot.Tool)), manifest.ToolDigest);
        Assert.Equal(stored.Bytes, PublishedCatalog.Encode(manifest));
        Assert.Equal(stored.Digest, snapshot.Digest);
        Assert.Equal(stored.Digest, PublishedCatalog.Digest(stored.Bytes));
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task ReadManifest_TamperedDigest_FailsClosed()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        using var admin = fixture.Client();
        var draft = await fixture.CreateDraftAsync(admin, BuiltInModelCatalog.MockVersionId, ct);
        var id = (await Body(PublishAsync(admin, draft, ct))).GetProperty("deploymentId").GetGuid();
        await fixture.DisposeAsync();

        await using var runtime = fixture.Runtime();
        var reader = new PublishedCatalog(runtime, new PublishedSnapshotCache());
        var good = await reader.ReadAsync(Scope, id, ct);
        Assert.True(good.IsSuccess);
        var corrupted = good.Value.Manifest with
        {
            DeploymentId = Guid.NewGuid()
        };
        await using var owner = await fixture.OpenOwnerAsync(ct);
        await using var insert = Command(owner, """
            INSERT INTO execution.deployments(org,project,deployment_id,digest,canonical_json)
            VALUES(@org,@project,@id,@digest,@json)
            """);
        insert.Parameters.AddWithValue("id", corrupted.DeploymentId);
        insert.Parameters.AddWithValue("digest", good.Value.Digest);
        var bytes = PublishedCatalog.Encode(corrupted);
        Assert.NotEqual(good.Value.Digest, PublishedCatalog.Digest(bytes));
        insert.Parameters.AddWithValue("json", bytes);
        await insert.ExecuteNonQueryAsync(ct);

        var result = await reader.ReadAsync(Scope, corrupted.DeploymentId, ct);
        Assert.False(result.IsSuccess);
        Assert.Equal("published_pin_invalid", result.Error!.Code);
        Assert.True((await reader.ReadAsync(Scope, id, ct)).IsSuccess);
    }

    private static async Task<(string Bytes, string Digest)> ReadReleaseAsync(
        PublicationFixture fixture,
        Guid deployment,
        CancellationToken cancellationToken)
    {
        await using var connection = await fixture.OpenOwnerAsync(cancellationToken);
        await using var command = Command(connection, """
            SELECT canonical_json,digest FROM execution.deployments WHERE org=@org AND project=@project AND deployment_id=@id
            """);
        command.Parameters.AddWithValue("id", deployment);
        await using var row = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await row.ReadAsync(cancellationToken));
        return (row.GetString(0), row.GetString(1));
    }
}
