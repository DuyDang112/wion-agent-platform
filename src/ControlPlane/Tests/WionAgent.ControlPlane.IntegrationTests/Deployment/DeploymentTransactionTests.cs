using System.Net.Http.Json;
using System.Net;
using WionAgent.ControlPlane.Tests.Deployment.Fixtures;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.Tests;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.Deployment.Fixtures.PublicationFixture;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Deployment;

[Collection(ControlPostgresCollection.Name)]
public sealed class DeploymentTransactionTests(PlatformTestPostgres postgres)
{
    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task Publish_FailureAfterSnapshot_RollsBackAllWrites()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        using var admin = fixture.Client();
        var draft = await fixture.CreateDraftAsync(admin, BuiltInModelCatalog.MockVersionId, ct);
        var before = await fixture.ReleaseStateAsync(ct);
        await InstallPublicationFaultAsync(fixture, ct);
        await Status(PublishAsync(admin, draft, ct), HttpStatusCode.InternalServerError);

        // The sequence survives rollback and records the trigger's same-transaction check.
        Assert.True(await fixture.ScalarAsync<bool>("SELECT is_called FROM control.p6_publication_fault_reached", ct));
        Assert.Equal(before, await fixture.ReleaseStateAsync(ct));
        await fixture.ExecuteAsync("DROP TRIGGER p6_publication_fault ON control.audit", ct);
        await Status(PublishAsync(admin, draft, ct), HttpStatusCode.OK);
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task Publish_DeploymentAccessInsertFails_LeavesNoImmutableSnapshots()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        using var admin = fixture.Client();
        var draft = await fixture.CreateDraftAsync(admin, BuiltInModelCatalog.MockVersionId, ct);
        var before = await fixture.ReleaseStateAsync(ct);
        await fixture.ExecuteAsync("""
            CREATE FUNCTION execution.p6_abort_access_insert() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                RAISE EXCEPTION 'P6 injected access insert failure';
            END $$;
            CREATE TRIGGER p6_access_fault BEFORE INSERT ON execution.deployment_access
                FOR EACH ROW EXECUTE FUNCTION execution.p6_abort_access_insert();
            """, ct);

        await Status(PublishAsync(admin, draft, ct), HttpStatusCode.InternalServerError);
        Assert.Equal(before, await fixture.ReleaseStateAsync(ct));
        await fixture.ExecuteAsync("DROP TRIGGER p6_access_fault ON execution.deployment_access", ct);
        await Status(PublishAsync(admin, draft, ct), HttpStatusCode.OK);
    }

    private static Task InstallPublicationFaultAsync(
        PublicationFixture fixture,
        CancellationToken cancellationToken) => fixture.ExecuteAsync("""
        CREATE SEQUENCE control.p6_publication_fault_reached;
        GRANT USAGE ON SEQUENCE control.p6_publication_fault_reached TO wion_control;
        CREATE FUNCTION control.p6_abort_publication() RETURNS trigger LANGUAGE plpgsql AS $$
        BEGIN
            IF NEW.action='draft.published' AND EXISTS (
                SELECT 1 FROM control.drafts d
                JOIN execution.deployments p ON (p.org,p.project,p.deployment_id)=(d.org,d.project,d.published_deployment)
                JOIN execution.deployment_access a
                  ON (a.org,a.project,a.deployment_id)=(p.org,p.project,p.deployment_id)
                JOIN execution.knowledge_access k
                  ON (k.org,k.project,k.deployment_id)=(p.org,p.project,p.deployment_id)
                WHERE (d.org,d.project,d.id,d.published_revision)=(NEW.org,NEW.project,NEW.target_id,NEW.revision)
                  AND d.xmin=pg_current_xact_id()::text::xid AND p.xmin=pg_current_xact_id()::text::xid AND a.xmin=pg_current_xact_id()::text::xid AND k.xmin=pg_current_xact_id()::text::xid
                  AND (SELECT count(*) FROM execution.definition_keys v
                       WHERE v.org=NEW.org AND v.project=NEW.project AND v.xmin=pg_current_xact_id()::text::xid
                         AND v.kind IN ('capability','workflow','knowledge'))=3
                  AND (SELECT count(*) FROM execution.published_versions v
                       WHERE v.org=NEW.org AND v.project=NEW.project AND v.xmin=pg_current_xact_id()::text::xid
                         AND v.kind IN ('capability','workflow','knowledge'))=3
            ) THEN
                PERFORM nextval('control.p6_publication_fault_reached');
            END IF;
            IF NEW.action='draft.published' THEN RAISE EXCEPTION 'P6 injected publication failure'; END IF;
            RETURN NEW;
        END $$;
        CREATE CONSTRAINT TRIGGER p6_publication_fault AFTER INSERT ON control.audit
          DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION control.p6_abort_publication();
        """, cancellationToken);

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task AdmitRun_ValidDeployment_CreatesSingleStartCommand()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        using var admin = fixture.Client();
        using var operatorClient = fixture.Client("operator");
        var deployment = await PublishForAdmissionAsync(fixture, admin, ct);
        Assert.True(await fixture.ScalarAsync<bool>(EmptyAdmission, ct));
        var run = Guid.NewGuid();
        var request = Run(deployment, run);
        var first = operatorClient.PostAsJsonAsync(Project + "/runs/", request, ct);
        var retry = operatorClient.PostAsJsonAsync(Project + "/runs/", request, ct);
        await Task.WhenAll(Status(first, HttpStatusCode.Accepted), Status(retry, HttpStatusCode.Accepted));

        await using var owner = await fixture.OpenOwnerAsync(ct);
        await using var command = Command(owner, """
            SELECT count(*)=1 FROM execution.outbox o JOIN execution.runs r USING(org,project,run_id)
            JOIN execution.artifacts a USING(org,project,run_id)
            JOIN execution.deployments d ON (r.org,r.project,r.deployment_id)=(d.org,d.project,d.deployment_id)
            WHERE o.org=@org AND o.project=@project AND o.run_id=@run AND r.deployment_id=@deployment
              AND o.command_id=@start AND o.sequence_no=0 AND o.kind='start' AND o.state='pending'
              AND r.temporal_run_id IS NULL AND r.status='accepted' AND a.kind='input'
              AND a.artifact_id=(r.start_json::jsonb #>> '{Input,ArtifactId}')::uuid
              AND a.digest=r.start_json::jsonb #>> '{Input,Sha256}'
              AND o.xmin=r.xmin AND a.xmin=r.xmin AND d.xmin<>r.xmin
            """);
        command.Parameters.AddWithValue("run", run);
        command.Parameters.AddWithValue("deployment", deployment);
        command.Parameters.AddWithValue("start", ExecutionIdentity.Derive(run, "outbox:start"));
        Assert.True((bool)(await command.ExecuteScalarAsync(ct))!);
        Assert.Equal(1, await fixture.ScalarAsync<int>("""
            SELECT count(*)::int FROM execution.outbox WHERE org=@org AND project=@project
            """, ct));
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task AdmitRun_FailedStartInsert_LeavesNoRun()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        using var admin = fixture.Client();
        var deployment = await PublishForAdmissionAsync(fixture, admin, ct);
        var before = await fixture.ReleaseStateAsync(ct);
        await fixture.ExecuteAsync("""
            CREATE FUNCTION execution.p6_abort_start() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW.kind='start' THEN RAISE EXCEPTION 'P6 injected start failure'; END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER p6_start_fault BEFORE INSERT ON execution.outbox
                FOR EACH ROW EXECUTE FUNCTION execution.p6_abort_start();
            """, ct);
        var request = Run(deployment, Guid.NewGuid());
        await Status(admin.PostAsJsonAsync(Project + "/runs/", request, ct), HttpStatusCode.InternalServerError);
        Assert.True(await fixture.ScalarAsync<bool>(EmptyAdmission, ct));
        Assert.Equal(before, await fixture.ReleaseStateAsync(ct));
        await fixture.ExecuteAsync("DROP TRIGGER p6_start_fault ON execution.outbox", ct);
        await Status(admin.PostAsJsonAsync(Project + "/runs/", request, ct), HttpStatusCode.Accepted);
    }

    private const string EmptyAdmission = """
        SELECT NOT EXISTS(SELECT 1 FROM execution.runs WHERE org=@org AND project=@project)
           AND NOT EXISTS(SELECT 1 FROM execution.artifacts WHERE org=@org AND project=@project)
           AND NOT EXISTS(SELECT 1 FROM execution.outbox WHERE org=@org AND project=@project)
        """;

    private static async Task<Guid> PublishForAdmissionAsync(
        PublicationFixture fixture,
        HttpClient admin,
        CancellationToken cancellationToken)
    {
        var draft = await fixture.CreateDraftAsync(admin, BuiltInModelCatalog.MockVersionId, cancellationToken);
        var result = await Body(PublishAsync(admin, draft, cancellationToken));
        return result.GetProperty("deploymentId").GetGuid();
    }
}
