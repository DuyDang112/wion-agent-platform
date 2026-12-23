using System.Net.Http.Json;
using System.Net;
using System.Text.Json;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.ControlPlane.Tests.Resources.Fixtures;
using WionAgent.Persistence.Tests;
using WionAgent.Workflow.Definitions;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;
using static WionAgent.ControlPlane.Tests.Resources.Fixtures.ResourceTestFixture;

namespace WionAgent.ControlPlane.Tests.Resources;

[Collection(ControlPostgresCollection.Name)]
public sealed class HttpCredentialRedactionTests(PlatformTestPostgres postgres)
{
    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task GetConnection_SecretReference_ReturnsRedactedResponse()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        using var environment = HttpEnvironment();
        await using var fixture = await StartAsync(postgres, ct);
        var observations = new ResourceTestObservations();
        await using var host = fixture.Instrument(observations);
        using var admin = fixture.CreateClient("platform-admin", host);
        var published = await fixture.PublishAsync(admin, Definition(), ct);
        var id = published.GetProperty("connectionId").GetGuid();
        var version = published.GetProperty("connectionVersionId").GetGuid();

        await AssertResponseAsync(admin.PutAsJsonAsync(
            Project + $"/connections/{id}/credential",
            new
            {
                connectionVersionId = version,
                expectedRevision = 1,
                secret = Canary
            },
            ct), HttpStatusCode.OK, Canary);
        await AssertResponseAsync(admin.PutAsJsonAsync(
            Organization + "/model-providers/openai",
            new
            {
                expectedRevision = 0,
                enabled = true,
                apiKey = Canary
            },
            ct), HttpStatusCode.NoContent, Canary);

        observations.ReadCommands.Clear();
        var connections = await Body(admin.GetAsync(Project + "/connections", ct));
        Assert.True(Assert.Single(connections.EnumerateArray()).GetProperty("hasCredential").GetBoolean());
        Assert.Single(observations.ReadCommands);
        Assert.DoesNotContain(
            "credential_cipher", observations.ReadCommands.Single(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Canary, connections.GetRawText());
        var providers = await observations.MeasureAsync(() => admin.GetStringAsync(
            Organization + "/model-providers", ct));
        Assert.Contains("\"hasCredential\":true", providers);
        Assert.DoesNotContain(Canary, providers);

        var (deployment, taskVersion) = await PublishWorkflowAsync(admin, ct);
        var manifest = await admin.GetStringAsync(Project + $"/deployments/{deployment}", ct);
        var raw = await fixture.ReadAsync<string>("""
            SELECT canonical_json FROM execution.deployments
            WHERE org=@org AND project=@project AND deployment_id=@id
            """, deployment, ct);
        var binding = await fixture.ReadAsync<Guid>("""
            SELECT connection_version FROM execution.task_versions
            WHERE org=@org AND project=@project AND capability_version=@id
            """, taskVersion, ct);
        Assert.Equal(version, binding);
        Assert.Contains(taskVersion.ToString(), manifest, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(Canary, manifest);
        Assert.DoesNotContain(Canary, raw);
        var knowledge = await observations.MeasureAsync(() => Body(
            admin.GetAsync(Project + $"/deployments/{deployment}/knowledge", ct)));
        Assert.Empty(knowledge.EnumerateArray());
        Assert.DoesNotContain(Canary, await admin.GetStringAsync(Project + "/audit", ct));
        var audit = await fixture.ReadAsync<string>("""
            SELECT string_agg(to_jsonb(a)::text, '') FROM control.audit a
            WHERE org=@org AND (project=@project OR project='00000000-0000-0000-0000-000000000000')
            """, id, ct);
        Assert.Contains("http.credential.changed", audit);
        Assert.Contains("organization.provider.changed", audit);
        Assert.DoesNotContain(Canary, audit);
        Assert.NotEmpty(observations.Logs);
        Assert.DoesNotContain(observations.Logs, message => message.Contains(Canary, StringComparison.Ordinal));
    }

    private static async Task<(Guid DeploymentId, Guid TaskVersionId)> PublishWorkflowAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        await Status(client.PostAsJsonAsync(Project + "/tasks/drafts", new
        {
            id,
            expectedRevision = 0,
            definition = HttpTask("p4-erp@1")
        }, cancellationToken), HttpStatusCode.Created);
        var task = await Body(client.PostAsJsonAsync(
            Project + $"/tasks/{id}/publish", new
            {
                expectedRevision = 1
            }, cancellationToken));
        var versionId = task.GetProperty("versionId").GetGuid();
        await Status(client.PutAsJsonAsync(Project + $"/tasks/versions/{versionId}/permission", new
        {
            enabled = true,
            expectedRevision = 1
        }, cancellationToken), HttpStatusCode.OK);

        var workflow = new WorkflowDefinition
        {
            Name = "p4-workflow",
            Entrypoint = "lookup",
            InputSchema = Input,
            MaxModelCalls = 0,
            MaxCostUsd = 0,
            Nodes =
            [
                new() { Id = "lookup", Type = "task", Uses = "p4.lookup@1", Next = "done" },
                new() { Id = "done", Type = "end", InputFrom = "lookup", Outcome = "found" }
            ]
        };
        var result = await Body(client.PostAsJsonAsync(Project + "/workflows/publish", new
        {
            workflow,
            provider = "mock",
            taskVersions = new[]
            {
                new { versionId = task.GetProperty("versionId"), digest = task.GetProperty("digest") }
            }
        }, cancellationToken));
        return (result.GetProperty("deploymentId").GetGuid(), versionId);
    }
}
