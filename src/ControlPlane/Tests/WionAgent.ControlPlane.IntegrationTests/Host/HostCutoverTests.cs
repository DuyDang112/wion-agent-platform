using Npgsql;
using System.Diagnostics;
using System.Net.Http.Json;
using System.Net;
using System.Text.Json;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.PostgreSql.Tenancy;
using WionAgent.Runtime.Infrastructure;
using Xunit.Abstractions;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Host;

public sealed class HostCutoverTests(
    ControlHostFixture fixture,
    ITestOutputHelper output) : IClassFixture<ControlHostFixture>
{
    [ControlHostFact]
    [Trait("Environment", "Testcontainers")]
    public async Task Metrics_Enabled_ExposesPrometheusText()
    {
        await using var api = await fixture.OpenApiAsync(metrics: true);
        using var metrics = await api.Client.GetAsync("metrics");
        Assert.Equal(HttpStatusCode.OK, metrics.StatusCode);
        Assert.Equal("text/plain", metrics.Content.Headers.ContentType?.MediaType);
    }

    [HostRollbackFact]
    [Trait("Environment", "Testcontainers")]
    public async Task Rollback_PreviousBinary_ReadsNewData()
    {
        var configuredBinary = Environment.GetEnvironmentVariable(HostRollbackFactAttribute.PreviousBinaryVariable)!;
        var binary = Path.GetFullPath(configuredBinary);
        Assert.True(File.Exists(binary), "The saved previous Control Plane binary is missing.");
        var run = Guid.NewGuid();
        var draft = Guid.NewGuid();
        var path = fixture.ProjectPath;
        var previous = await ReadPreviousReleaseAsync(binary, path);
        Guid deployment;
        JsonElement draftBefore;
        JsonElement deploymentBefore;
        JsonElement runBefore;
        await using (var current = await fixture.OpenApiAsync())
        {
            deployment = await PublishFromDraftAsync(current, path, draft);
            await Status(
                current.Client.PostAsJsonAsync($"{path}/runs", Run(deployment, run)),
                HttpStatusCode.Accepted);
            draftBefore = await Body(current.Client.GetAsync($"{path}/drafts/{draft}"));
            deploymentBefore = await Body(current.Client.GetAsync($"{path}/deployments/{deployment}"));
            runBefore = await Body(current.Client.GetAsync($"{path}/runs/{run}"));
            await MeasureAsync(current, "Current", $"{path}/drafts/{draft}");
        }

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var source = ScopedPostgresConnection.CreateDataSource(fixture.RuntimeConnection);
        var runtime = new PublishedCatalog(source, new PublishedSnapshotCache());
        var oldManifest = await runtime.ReadAsync(fixture.Scope, previous, deadline.Token);
        var newManifest = await runtime.ReadAsync(fixture.Scope, deployment, deadline.Token);
        Assert.True(oldManifest.IsSuccess, oldManifest.Error?.Code);
        Assert.True(newManifest.IsSuccess, newManifest.Error?.Code);
        var released = newManifest.Value.Manifest;
        Assert.Equal("dag-v5", released.Plan!.CompilerVersion);
        Assert.Equal(deploymentBefore.GetProperty("deployment").GetProperty("digest").GetString(),
            newManifest.Value.Digest);
        var before = await ReadAdmissionAsync(source, run, deadline.Token);

        await using var rollback = await fixture.OpenApiAsync(binary: binary);
        rollback.Authenticate("platform-admin");
        Assert.True(JsonElement.DeepEquals(
            draftBefore,
            await Body(rollback.Client.GetAsync($"{path}/drafts/{draft}"))));
        Assert.True(JsonElement.DeepEquals(deploymentBefore,
            await Body(rollback.Client.GetAsync($"{path}/deployments/{deployment}"))));
        Assert.True(JsonElement.DeepEquals(runBefore, await Body(rollback.Client.GetAsync($"{path}/runs/{run}"))));
        await Status(
            rollback.Client.PostAsJsonAsync($"{path}/runs", Run(deployment, run)),
            HttpStatusCode.Accepted);
        Assert.Equal(before, await ReadAdmissionAsync(source, run, deadline.Token));
        await MeasureAsync(rollback, "Previous", $"{path}/drafts/{draft}");
    }

    private async Task<Guid> ReadPreviousReleaseAsync(
        string binary,
        string path)
    {
        await using var previous = await fixture.OpenApiAsync(binary: binary);
        previous.Authenticate("platform-admin");
        return await PublishAsync(previous, path);
    }

    private static async Task<Guid> PublishFromDraftAsync(
        AuthoringHarness api,
        string path,
        Guid draft)
    {
        api.Authenticate("platform-admin");
        var model = await Body(api.Client.PostAsJsonAsync("v1/platform/model-versions", new
        {
            provider = "mock",
            inputUsdPerToken = .000037m,
            outputUsdPerToken = .000041m
        }));
        var modelId = model.GetProperty("id").GetGuid();
        await GrantAsync(api, path, modelId);
        var example = await Body(api.Client.GetAsync($"{path}/catalog/examples/refund-dynamic"));
        var definition = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(example.GetRawText())!;
        definition["modelVersionId"] = JsonSerializer.SerializeToElement(modelId);
        await Status(api.Client.PutAsJsonAsync($"{path}/drafts/workflows", new
        {
            id = draft,
            expectedRevision = 0,
            definition
        }), HttpStatusCode.Created);
        var published = await Body(api.Client.PostAsJsonAsync($"{path}/drafts/{draft}/publish", new
        {
            expectedRevision = 1
        }));
        return published.GetProperty("deploymentId").GetGuid();
    }

    private async Task<string> ReadAdmissionAsync(
        NpgsqlDataSource source,
        Guid run,
        CancellationToken cancellationToken)
    {
        await using var connection = await ScopedPostgresConnection.OpenAsync(
            source, fixture.Scope, cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT r.status,o.command_id,o.state,
                (SELECT count(*) FROM execution.artifacts a WHERE a.org=r.org AND a.project=r.project
                    AND a.run_id=r.run_id AND a.kind='input')
            FROM execution.runs r JOIN execution.outbox o USING(org,project,run_id)
            WHERE r.org=@org AND r.project=@project AND r.run_id=@run AND o.sequence_no=0
            """, connection);
        command.Parameters.AddWithValue("org", fixture.Scope.OrganizationId);
        command.Parameters.AddWithValue("project", fixture.Scope.ProjectId);
        command.Parameters.AddWithValue("run", run);
        await using var row = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await row.ReadAsync(cancellationToken));
        Assert.Equal("accepted", row.GetString(0));
        Assert.Equal("pending", row.GetString(2));
        Assert.Equal(1, row.GetInt64(3));
        return row.GetGuid(1).ToString();
    }

    private async Task MeasureAsync(
        AuthoringHarness api,
        string label,
        string path)
    {
        var elapsed = new double[20];
        await Body(api.Client.GetAsync(path));
        for (var index = 0; index < elapsed.Length; index++)
        {
            var start = Stopwatch.GetTimestamp();
            await Body(api.Client.GetAsync(path));
            elapsed[index] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        Array.Sort(elapsed);
        output.WriteLine($"{label} GET draft, n=20, p50={elapsed[9]:F2} ms, p95={elapsed[18]:F2} ms, 0 errors.");
    }

}
