using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.ControlPlane.Tests.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Deployment;

[Collection(ControlComposeCollection.Name)]
public sealed class RunListTests
{
    [ControlComposeFact]
    [Trait("Environment", "Compose")]
    public async Task ListRuns_LargeTenantHistories_ReturnsBoundedScopedFilteredPages()
    {
        await using var admin = ControlComposeFixture.OpenApi();
        await using var reader = ControlComposeFixture.OpenApi();
        var org = Guid.NewGuid();
        var otherOrg = Guid.NewGuid();
        var project = Guid.NewGuid();
        var deployment = Guid.NewGuid();
        var otherDeployment = Guid.NewGuid();
        var local = await CreateAsync(admin, org, project);
        var foreign = await CreateAsync(admin, otherOrg, project);
        await SeedHistoryAsync(org, project, deployment);
        await SeedHistoryAsync(otherOrg, project, otherDeployment);

        await SetReaderAsync(admin.Client, local, "reader");
        reader.Authenticate("reader");
        var runs = local + "/runs";
        var combined = $"{runs}?status=needs_reconciliation&deploymentId={deployment}";
        await AssertPagesAsync(reader.Client, runs, combined);

        var byStatus = await Body(reader.Client.GetAsync(runs + "?status=needs_reconciliation&limit=100"));
        Assert.Equal(24, byStatus.GetArrayLength());
        var byDeployment = await Body(reader.Client.GetAsync(runs + $"?deploymentId={deployment}"));
        Assert.Equal(30, byDeployment.GetArrayLength());
        Assert.All(byDeployment.EnumerateArray(), row =>
            Assert.Equal(deployment, row.GetProperty("deploymentId").GetGuid()));

        await Status(
            reader.Client.GetAsync(foreign + $"/runs?deploymentId={otherDeployment}"),
            HttpStatusCode.Forbidden);
        var scoped = await Body(reader.Client.GetAsync(runs + $"?deploymentId={otherDeployment}"));
        Assert.Empty(scoped.EnumerateArray());
        var foreignPage = await Body(admin.Client.GetAsync(
            foreign + $"/runs?status=needs_reconciliation&deploymentId={otherDeployment}"));
        Assert.Equal(24, foreignPage.GetArrayLength());
        Assert.All(foreignPage.EnumerateArray(), row =>
            Assert.Equal(otherDeployment, row.GetProperty("deploymentId").GetGuid()));

        await AssertInvalidQueriesAsync(reader.Client, runs);
        await SetReaderAsync(admin.Client, local, null);
        await Status(reader.Client.GetAsync(combined), HttpStatusCode.Forbidden);
    }

    private static async Task AssertPagesAsync(
        HttpClient client,
        string runs,
        string filtered)
    {
        var unfiltered = await Body(client.GetAsync(runs));
        Assert.Equal(50, unfiltered.GetArrayLength());
        Assert.Equal(RunId(31), unfiltered[0].GetProperty("runId").GetGuid());
        var atCap = await Body(client.GetAsync(runs + "?offset=10000&limit=100"));
        Assert.Equal(100, atCap.GetArrayLength());
        Assert.Equal(RunId(10031), atCap[0].GetProperty("runId").GetGuid());

        var first = await Body(client.GetAsync(filtered + "&limit=12"));
        var second = await Body(client.GetAsync(filtered + "&limit=12&offset=12"));
        Assert.Equal(12, first.GetArrayLength());
        Assert.Equal(12, second.GetArrayLength());
        var rows = first.EnumerateArray().Concat(second.EnumerateArray()).ToArray();
        Assert.Equal(
            Enumerable.Range(1, 24).Select(RunId),
            rows.Select(row => row.GetProperty("runId").GetGuid()));
        Assert.All(rows, row =>
            Assert.Equal("needs_reconciliation", row.GetProperty("status").GetString()));
        Assert.Equal(
            ["createdAt", "deploymentId", "limit", "reserved", "revision", "runId", "spent", "status"],
            first[0].EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Empty((await Body(client.GetAsync(filtered + "&offset=24"))).EnumerateArray());
    }

    private static async Task AssertInvalidQueriesAsync(
        HttpClient client,
        string runs)
    {
        string[] invalidQueries =
        [
            "status=waiting_approval",
            "deploymentId=invalid",
            $"deploymentId={Guid.Empty}",
            "offset=-1",
            "offset=10001",
            "limit=0",
            "limit=101"
        ];
        foreach (var query in invalidQueries)
        {
            var problem = await Body(client.GetAsync($"{runs}?{query}"), HttpStatusCode.UnprocessableEntity);
            Assert.Equal("request_invalid", problem.GetProperty("code").GetString());
        }
    }

    private static Task SetReaderAsync(
        HttpClient client,
        string path,
        string? role) =>
        Status(client.PutAsJsonAsync(path + "/members", new
        {
            subject = "local:reader",
            role
        }), HttpStatusCode.NoContent);

    private static Guid RunId(int index) => Guid.Parse($"00000000-0000-0000-0000-{index:D12}");

    private static async Task SeedHistoryAsync(
        Guid org,
        Guid project,
        Guid deployment)
    {
        await using var connection = ControlComposeFixture.AdminConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO execution.runs
                (org, project, run_id, deployment_id, manifest_digest, admission_fingerprint,
                 status, budget_limit, created_at, result_json, start_json)
            SELECT @org, @project, ('00000000-0000-0000-0000-' || lpad(n::text, 12, '0'))::uuid,
                CASE WHEN n <= 30 THEN @deployment ELSE @other END, 'fixture-digest', 'fixture-fingerprint',
                CASE WHEN n <= 24 THEN 'needs_reconciliation' ELSE 'failed' END, 1,
                CASE WHEN n <= 30 THEN timestamptz '2020-01-01 UTC' ELSE timestamptz '2020-01-02 UTC' END,
                '{"fixture":"result"}', '{"fixture":"input"}'
            FROM generate_series(1, 12050) AS n
            """;
        command.Parameters.AddWithValue("org", org);
        command.Parameters.AddWithValue("project", project);
        command.Parameters.AddWithValue("deployment", deployment);
        command.Parameters.AddWithValue("other", Guid.NewGuid());
        Assert.Equal(12_050, await command.ExecuteNonQueryAsync());
    }
}
