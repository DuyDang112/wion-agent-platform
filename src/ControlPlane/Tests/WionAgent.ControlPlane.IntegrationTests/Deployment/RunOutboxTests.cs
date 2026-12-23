using System.Net.Http.Json;
using System.Net;
using System.Text.Json;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Deployment;

[Collection(ControlComposeCollection.Name)]
public sealed class RunOutboxTests
{
    [ControlComposeFact]
    [Trait("Environment", "Compose")]
    public async Task AdmitAndCancelRun_DispatcherOffline_CommitsEachCommandOnce()
    {
        await using var api = ControlComposeFixture.OpenApi();
        var org = Guid.NewGuid();
        var project = Guid.NewGuid();
        var path = await CreateAsync(api, org, project);
        var deployment = await PublishAsync(api, path);
        var run = Guid.NewGuid();
        var location = $"{path}/runs/{run}";
        var request = Run(deployment, run);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var admission = await Body(api.Client.PostAsJsonAsync(path + "/runs", request), HttpStatusCode.Accepted);
            Assert.Equal(run, admission.GetProperty("runId").GetGuid());
            Assert.Equal(deployment, admission.GetProperty("deploymentId").GetGuid());
            Assert.Equal("/" + location, admission.GetProperty("statusUrl").GetString());
        }

        var started = ExecutionIdentity.Derive(run, "outbox:start");
        await AssertStateAsync(api, location, "accepted");
        await AssertPendingAsync(org, project, run, "accepted", [("start", started)]);

        var commandId = Guid.NewGuid();
        var cancel = location + "/cancel";
        await Status(api.Client.PostAsJsonAsync(cancel, new
        {
            commandId
        }), HttpStatusCode.NoContent);
        await Status(api.Client.PostAsJsonAsync(cancel, new
        {
            commandId
        }), HttpStatusCode.NoContent);
        await Status(api.Client.PostAsJsonAsync(cancel, new
        {
            commandId = Guid.NewGuid()
        }), HttpStatusCode.Conflict);

        await AssertStateAsync(api, location, "cancel_requested");
        await AssertPendingAsync(org, project, run, "cancel_requested", [("start", started), ("cancel", commandId)]);
    }

    private static async Task AssertStateAsync(AuthoringHarness api, string location, string status)
    {
        var snapshot = await api.Client.GetFromJsonAsync<JsonElement>(location);
        Assert.Equal(status, snapshot.GetProperty("status").GetString());
        var steps = await api.Client.GetFromJsonAsync<JsonElement>(location + "/steps");
        Assert.Empty(steps.EnumerateArray());
        await Status(api.Client.GetAsync(location + "/output"), HttpStatusCode.Conflict);
    }

    private static async Task AssertPendingAsync(
        Guid org,
        Guid project,
        Guid run,
        string status,
        (string Kind, Guid Command)[] expected)
    {
        await using var connection = ControlComposeFixture.AdminConnection();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT r.status, r.temporal_run_id,
                (SELECT count(*) FROM execution.runs AS admitted
                 WHERE (admitted.org, admitted.project, admitted.run_id) = (r.org, r.project, r.run_id)),
                (SELECT count(*) FROM execution.artifacts AS artifact
                 WHERE (artifact.org, artifact.project, artifact.run_id) = (r.org, r.project, r.run_id)),
                EXISTS (
                    SELECT FROM execution.artifacts AS artifact
                    WHERE (artifact.org, artifact.project, artifact.run_id) = (r.org, r.project, r.run_id)
                      AND artifact.kind = 'input'
                      AND artifact.artifact_id = (r.start_json::jsonb #>> '{Input,ArtifactId}')::uuid
                      AND artifact.digest = r.start_json::jsonb #>> '{Input,Sha256}'),
                o.kind, o.command_id, o.sequence_no, o.state, o.attempts, o.lease
            FROM execution.runs AS r
            JOIN execution.outbox AS o USING (org, project, run_id)
            WHERE (r.org, r.project, r.run_id) = (@org, @project, @run)
            ORDER BY o.sequence_no
            """;
        command.Parameters.AddWithValue("org", org);
        command.Parameters.AddWithValue("project", project);
        command.Parameters.AddWithValue("run", run);

        await using var rows = await command.ExecuteReaderAsync();
        for (var sequence = 0; sequence < expected.Length; sequence++)
        {
            Assert.True(await rows.ReadAsync());
            Assert.Equal(status, rows.GetString(0));
            Assert.True(rows.IsDBNull(1));
            Assert.Equal(1L, rows.GetInt64(2));
            Assert.Equal(1L, rows.GetInt64(3));
            Assert.True(rows.GetBoolean(4));
            Assert.Equal(expected[sequence].Kind, rows.GetString(5));
            Assert.Equal(expected[sequence].Command, rows.GetGuid(6));
            Assert.Equal(sequence, rows.GetInt32(7));
            Assert.Equal("pending", rows.GetString(8));
            Assert.Equal(0, rows.GetInt32(9));
            Assert.True(rows.IsDBNull(10));
        }

        Assert.False(await rows.ReadAsync());
    }
}
