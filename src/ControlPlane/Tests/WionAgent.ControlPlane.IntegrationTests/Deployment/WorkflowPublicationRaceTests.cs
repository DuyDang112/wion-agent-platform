using System.Net.Http.Json;
using System.Net;
using WionAgent.ControlPlane.Tests.Deployment.Fixtures;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.Tests;
using WionAgent.Runtime.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.Deployment.Fixtures.PublicationFixture;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Deployment;

[Collection(ControlPostgresCollection.Name)]
public sealed class WorkflowPublicationRaceTests(PlatformTestPostgres postgres)
{
    private const string DirectoryQuery = "%control.organizations%FOR SHARE%";

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task Publish_ChangedDraftDuringCompile_RejectsStaleSnapshot()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        using var admin = fixture.Client();
        using var publisher = fixture.Client("publisher");
        var draft = await fixture.CreateDraftAsync(admin, BuiltInModelCatalog.MockVersionId, ct);
        var before = await fixture.ReleaseStateAsync(ct);
        await using var owner = await fixture.OpenOwnerAsync(ct);
        await using var gate = await owner.BeginTransactionAsync(ct);
        await PublicationBarrier.HoldAsync(owner, gate, ct);
        var attempt = PublishAsync(publisher, draft, ct);
        await PublicationBarrier.WaitForPublishersAsync(fixture, DirectoryQuery, 1, ct);

        await PutDraftAsync(admin, "workflows", draft.Id, 1,
            draft.Bundle with
            {
                Workflow = draft.Bundle.Workflow! with
                {
                    Version = 9
                }
            }, HttpStatusCode.OK, ct);
        await gate.CommitAsync(ct);
        await Status(attempt, HttpStatusCode.Conflict);
        Assert.Equal(before, await fixture.ReleaseStateAsync(ct));
        var current = await Body(admin.GetAsync($"{Project}/drafts/{draft.Id}", ct));
        Assert.Equal(2, current.GetProperty("draft").GetProperty("revision").GetInt64());
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task Publish_GrantRevokedBeforeCommit_DeniesPublication()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        using var admin = fixture.Client();
        using var publisher = fixture.Client("publisher");
        var draft = await fixture.CreateDraftAsync(admin, BuiltInModelCatalog.MockVersionId, ct);
        var before = await fixture.ReleaseStateAsync(ct);
        await using var owner = await fixture.OpenOwnerAsync(ct);
        await using var gate = await owner.BeginTransactionAsync(ct);
        await PublicationBarrier.HoldAsync(owner, gate, ct);
        var attempt = PublishAsync(publisher, draft, ct);
        await PublicationBarrier.WaitForPublishersAsync(fixture, DirectoryQuery, 1, ct);

        await using var revoke = Command(owner, """
            DELETE FROM control.project_members WHERE org=@org AND project=@project AND subject='local:publisher'
            """, gate);
        Assert.Equal(1, await revoke.ExecuteNonQueryAsync(ct));
        await gate.CommitAsync(ct);
        await Status(attempt, HttpStatusCode.Forbidden);
        Assert.Equal(before, await fixture.ReleaseStateAsync(ct));
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task Publish_ModelDisabledUnderExclusiveLock_DeniesExactPin()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        using var admin = fixture.Client();
        var model = BuiltInModelCatalog.MockVersionId;
        var draft = await fixture.CreateDraftAsync(admin, model, ct);
        var before = await fixture.ReleaseStateAsync(ct);
        await using var owner = await fixture.OpenOwnerAsync(ct);
        await using var gate = await owner.BeginTransactionAsync(ct);
        await ModelRegistry.LockAsync(owner, gate, model, exclusive: true, ct);
        var attempt = PublishAsync(admin, draft, ct);
        await PublicationBarrier.WaitForPublishersAsync(fixture, "%pg_advisory_xact_lock_shared%2020%", 1, ct);

        await using var revoke = Command(owner, """
            UPDATE execution.platform_model_catalog SET enabled=false,revision=revision+1 WHERE model_version=@model
            """, gate);
        revoke.Parameters.AddWithValue("model", model);
        Assert.Equal(1, await revoke.ExecuteNonQueryAsync(ct));
        await gate.CommitAsync(ct);
        await Status(attempt, HttpStatusCode.UnprocessableEntity);
        Assert.Equal(before, await fixture.ReleaseStateAsync(ct));
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task Publish_ConcurrentRetry_DoesNotDuplicateRelease()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        using var admin = fixture.Client();
        using var publisher = fixture.Client("publisher");
        using var duplicate = fixture.Client("publisher");
        var draft = await fixture.CreateDraftAsync(admin, BuiltInModelCatalog.MockVersionId, ct);
        await using var owner = await fixture.OpenOwnerAsync(ct);
        await using var gate = await owner.BeginTransactionAsync(ct);
        await PublicationBarrier.HoldAsync(owner, gate, ct);
        var first = PublishAsync(publisher, draft, ct);
        var second = PublishAsync(duplicate, draft, ct);
        await PublicationBarrier.WaitForPublishersAsync(fixture, DirectoryQuery, 2, ct);
        await gate.CommitAsync(ct);

        var results = await Task.WhenAll(Body(first), Body(second));
        var id = results[0].GetProperty("deploymentId").GetGuid();
        Assert.Equal(id, results[1].GetProperty("deploymentId").GetGuid());
        Assert.Equal(1, await fixture.ScalarAsync<int>("""
            SELECT count(*)::int FROM control.audit WHERE org=@org AND project=@project AND action='draft.published'
            """, ct));
        Assert.Equal(0, await fixture.ScalarAsync<int>("""
            SELECT count(*)::int FROM execution.outbox WHERE org=@org AND project=@project
            """, ct));
        var releases = await Body(admin.GetAsync(Project + "/deployments/", ct));
        Assert.Equal(id, Assert.Single(releases.EnumerateArray()).GetProperty("deploymentId").GetGuid());
    }
}
