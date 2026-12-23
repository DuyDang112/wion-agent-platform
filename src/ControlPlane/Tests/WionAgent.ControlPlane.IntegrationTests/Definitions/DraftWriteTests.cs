using System.Net.Http.Json;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.Json;
using WionAgent.ControlPlane.Tests.Definitions.Fixtures;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.Tests;
using WionAgent.Workflow.Definitions;
using Xunit;
using static WionAgent.ControlPlane.Tests.Definitions.Fixtures.DraftTestFixture;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Definitions;

[Collection(ControlPostgresCollection.Name)]
public sealed class DraftWriteTests(PlatformTestPostgres postgres)
{
    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task UpdateDraft_ValidInput_PersistsAndReadsBack()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        await fixture.ExecuteOwnerAsync("""
            UPDATE control.drafts
            SET published_deployment = (SELECT deployment_id FROM execution.deployments
                WHERE org=@org AND project=@project ORDER BY deployment_id LIMIT 1), published_revision = 1
            WHERE org=@org AND project=@project AND id=@id
            """, ct);
        var (before, _) = await fixture.ReadStateAsync(DraftId, ControlTestDatabase.A1, ct);
        Assert.NotNull(before.PublishedDeployment);
        using var writer = fixture.Client();
        using var reader = fixture.Client("reader");
        var agent = await fixture.AgentAsync(writer, "p3-edited", ct);
        var result = await Body(PutAgentAsync(writer, fixture.Project, DraftId, 1, agent, ct));
        Assert.Equal(2, result.GetProperty("revision").GetInt64());

        var detail = await Body(reader.GetAsync($"{fixture.Project}/drafts/{DraftId}", ct));
        Assert.Equal("p3-edited", detail.GetProperty("definition").GetProperty("name").GetString());
        var revision = detail.GetProperty("draft");
        Assert.Equal(agent["version"]!.GetValue<int>(),
            detail.GetProperty("definition").GetProperty("version").GetInt32());
        Assert.Equal(before.PublishedDeployment, revision.GetProperty("publishedDeployment").GetGuid());
        Assert.Equal(1, revision.GetProperty("publishedRevision").GetInt64());
        Assert.False(revision.GetProperty("archived").GetBoolean());

        var (after, audit) = await fixture.ReadStateAsync(DraftId, ControlTestDatabase.A1, ct);
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var expectedJson = JsonSerializer.Serialize(agent.Deserialize<CapabilityDefinition>(options), options);
        Assert.Equal(expectedJson, after.Body);
        using var stored = JsonDocument.Parse(after.Body);
        Assert.True(JsonElement.DeepEquals(stored.RootElement, detail.GetProperty("definition")));
        Assert.Equal("agent", after.Kind);
        Assert.Equal(before.PublishedDeployment, after.PublishedDeployment);
        Assert.True(after.UpdatedAt > before.UpdatedAt);
        var committed = Assert.Single(audit);
        Assert.Equal(("local:editor", "draft.updated", 2L), (committed.Actor, committed.Action, committed.Revision));
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task UpdateDraft_InvalidOrImmutable_LeavesStateUnchanged()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        using var client = fixture.Client();
        using var reader = fixture.Client("reader");
        var agent = await fixture.AgentAsync(client, "p3-valid", ct);
        await Status(PutAgentAsync(reader, fixture.Project, DraftId, 1, agent, ct), HttpStatusCode.Forbidden);
        var invalid = agent.DeepClone();
        invalid["kind"] = "activity";
        var problem = await Body(PutAgentAsync(client, fixture.Project, DraftId, 1, invalid, ct),
            HttpStatusCode.UnprocessableEntity);
        Assert.Equal("definition_rejected", problem.GetProperty("code").GetString());
        var initial = await fixture.ReadStateAsync(DraftId, ControlTestDatabase.A1, ct);
        Assert.Equal(1, initial.Draft.Revision);
        Assert.Empty(initial.Audit);

        await Status(client.DeleteAsync($"{fixture.Project}/drafts/{DraftId}?expectedRevision=1", ct),
            HttpStatusCode.NoContent);
        await Status(PutAgentAsync(client, fixture.Project, DraftId, 2, agent, ct), HttpStatusCode.Conflict);
        var archived = await fixture.ReadStateAsync(DraftId, ControlTestDatabase.A1, ct);
        Assert.True(archived.Draft.Archived);
        Assert.Equal(2, archived.Draft.Revision);
        Assert.Equal(initial.Draft.Body, archived.Draft.Body);
        Assert.Equal("draft.archived", Assert.Single(archived.Audit).Action);
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public Task UpdateDraft_ConcurrentEdits_CommitsOneRevision() =>
        RaceAsync(1, "UPDATE control.drafts", HttpStatusCode.OK, "draft.updated");

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public Task CreateDraft_ConcurrentDuplicate_EnforcesBusinessKey() =>
        RaceAsync(0, "INSERT INTO control.drafts", HttpStatusCode.Created, "draft.created");

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task UpdateDraft_ForeignScope_CannotChangeRow()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        using var client = fixture.Client();
        var agent = await fixture.AgentAsync(client, "p3-foreign", ct);
        var id = Guid.NewGuid();
        await Status(PutAgentAsync(client, fixture.Project, id, 0, agent, ct), HttpStatusCode.Created);
        var foreign = ProjectPath(ControlTestDatabase.B);
        await Status(client.GetAsync($"{foreign}/drafts/{id}", ct), HttpStatusCode.NotFound);
        await Status(PutAgentAsync(client, foreign, id, 1, agent, ct), HttpStatusCode.Conflict);
        var (row, audit) = await fixture.ReadStateAsync(id, ControlTestDatabase.A1, ct);
        Assert.Equal(1, row.Revision);
        Assert.Equal("draft.created", Assert.Single(audit).Action);
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task UpdateGraph_DanglingReference_RejectsEntireChange()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        using var client = fixture.Client();
        var example = await Body(client.GetAsync(fixture.Project + "/catalog/examples/refund-parallel", ct));
        var definition = JsonNode.Parse(example.GetRawText())!;
        var route = fixture.Project + "/drafts/workflows";
        var id = Guid.NewGuid();
        await Status(client.PutAsJsonAsync(route, new
        {
            id,
            expectedRevision = 0,
            definition
        }, ct),
            HttpStatusCode.Created);
        definition["workflow"]!["entrypoint"] = "dangling";

        var rejected = await Body(
            client.PutAsJsonAsync(route, new
            {
                id,
                expectedRevision = 1,
                definition
            }, ct),
            HttpStatusCode.UnprocessableEntity);
        Assert.Equal("definition_rejected", rejected.GetProperty("code").GetString());
        var (row, audit) = await fixture.ReadStateAsync(id, ControlTestDatabase.A1, ct);
        Assert.Equal(1, row.Revision);
        using var body = JsonDocument.Parse(row.Body);
        Assert.Equal(example.GetProperty("workflow").GetProperty("entrypoint").GetString(),
            body.RootElement.GetProperty("workflow").GetProperty("entrypoint").GetString());
        Assert.Equal("draft.created", Assert.Single(audit).Action);
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task UpdateDraft_AuditCommitFails_RollsBackDraftAndAudit()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        await fixture.ExecuteOwnerAsync("""
            CREATE FUNCTION control.p3_fail_audit() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION USING ERRCODE = '23514', MESSAGE = 'P3 injected audit failure';
            END $$;
            CREATE CONSTRAINT TRIGGER p3_fail_audit AFTER INSERT ON control.audit
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION control.p3_fail_audit();
            """, ct);

        using var client = fixture.Client();
        var agent = await fixture.AgentAsync(client, "p3-rollback", ct);
        var (before, _) = await fixture.ReadStateAsync(DraftId, ControlTestDatabase.A1, ct);
        await Status(PutAgentAsync(client, fixture.Project, DraftId, 1, agent, ct),
            HttpStatusCode.InternalServerError);
        var (after, audit) = await fixture.ReadStateAsync(DraftId, ControlTestDatabase.A1, ct);
        Assert.Equal(before.Revision, after.Revision);
        Assert.Equal(before.Name, after.Name);
        Assert.Equal(before.Body, after.Body);
        Assert.Equal(before.UpdatedAt, after.UpdatedAt);
        Assert.Empty(audit);
    }

    private async Task RaceAsync(
        long revision,
        string statement,
        HttpStatusCode successStatus,
        string action)
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        var barrier = new DraftWriteBarrier(statement);
        await using var host = fixture.Intercept(barrier);
        using var editor = fixture.Client("editor", host);
        using var admin = fixture.Client("platform-admin", host);
        var id = revision == 0 ? Guid.NewGuid() : DraftId;
        var agent1 = await fixture.AgentAsync(editor, "p3-first", ct);
        var agent2 = await fixture.AgentAsync(admin, "p3-second", ct);

        var responses = await Task.WhenAll(
            PutAgentAsync(editor, fixture.Project, id, revision, agent1, ct),
            PutAgentAsync(admin, fixture.Project, id, revision, agent2, ct));
        using var first = responses[0];
        using var second = responses[1];
        Assert.Single(responses, response => response.StatusCode == successStatus);
        var loser = Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Conflict);
        var conflict = await loser.Content.ReadFromJsonAsync<JsonElement>(ct);
        Assert.Equal("revision_conflict", conflict.GetProperty("code").GetString());

        var writers = barrier.Writers;
        Assert.Equal(2, writers.Select(writer => writer.ContextId).Distinct().Count());
        Assert.Equal(2, writers.Select(writer => writer.ProcessId).Distinct().Count());
        Assert.All(writers, writer => Assert.Equal(revision + 1, writer.Revision));
        if (revision > 0)
        {
            Assert.All(writers, writer => Assert.Equal(revision, writer.OriginalRevision));
        }

        var (row, audit) = await fixture.ReadStateAsync(id, ControlTestDatabase.A1, ct);
        var editorWon = first.StatusCode == successStatus;
        Assert.Equal(revision + 1, row.Revision);
        Assert.Equal(editorWon ? "p3-first" : "p3-second", row.Name);
        var entry = Assert.Single(audit);
        Assert.Equal(editorWon ? "local:editor" : "local:platform-admin", entry.Actor);
        Assert.Equal(action, entry.Action);
        Assert.Equal(revision + 1, entry.Revision);
    }
}
