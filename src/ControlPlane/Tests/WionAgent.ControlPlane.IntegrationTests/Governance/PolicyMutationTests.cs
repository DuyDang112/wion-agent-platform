using System.Net.Http.Json;
using System.Net;
using WionAgent.ControlPlane.Tests.Governance.Fixtures;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.Tests;
using WionAgent.Runtime.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.Governance.Fixtures.GovernanceTestFixture;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Governance;

[Collection(ControlPostgresCollection.Name)]
public sealed class PolicyMutationTests(PlatformTestPostgres postgres)
{
    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task RevokeGrant_ExistingSession_DeniesNextOperation()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        using var admin = fixture.Client();
        using var reader = fixture.Client("reader");
        var path = Project + "/settings";
        await Status(reader.GetAsync(path, ct), HttpStatusCode.OK);

        var members = Project + "/members";
        await Status(admin.PutAsJsonAsync(members, new
        {
            subject = "local:reader",
            role = (string?)null
        }, ct),
            HttpStatusCode.NoContent);
        await Status(reader.GetAsync(path, ct), HttpStatusCode.Forbidden);
        var memberCount = await fixture.ScalarAsync<long>("""
            SELECT count(*) FROM control.project_members WHERE org=@org AND project=@project AND subject='local:reader'
            """, Scope.ProjectId, ct);
        var audit = await fixture.ScalarAsync<long>("""
            SELECT count(*) FROM control.audit WHERE org=@org AND project=@project AND action='membership.revoked'
            """, Scope.ProjectId, ct);
        Assert.Equal(0, memberCount);
        Assert.Equal(1, audit);
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task UpdatePolicy_StaleRevision_ReturnsConflict()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        using var admin = fixture.Client();
        var path = Project + "/settings";
        var first = admin.PutAsJsonAsync(path, Policy(1, 7), ct);
        var second = admin.PutAsJsonAsync(path, Policy(1, 11), ct);
        await Task.WhenAll(first, second);
        using var firstResponse = await first;
        using var secondResponse = await second;
        Assert.Single(new[] { firstResponse, secondResponse }, response => response.StatusCode == HttpStatusCode.OK);
        Assert.Single(
            new[] { firstResponse, secondResponse },
            response => response.StatusCode == HttpStatusCode.Conflict);

        var current = await Body(admin.GetAsync(path, ct));
        Assert.Equal(2, current.GetProperty("revision").GetInt64());
        Assert.Equal(firstResponse.IsSuccessStatusCode ? 7 : 11, current.GetProperty("maxActiveRuns").GetInt32());
        var audit = await fixture.ScalarAsync<long>("""
            SELECT count(*) FROM control.audit WHERE org=@org AND project=@project AND action='project.settings.updated'
            """, Scope.ProjectId, ct);
        Assert.Equal(1, audit);
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task ChangeGrant_AuditFailure_RevertsPermission()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        using var admin = fixture.Client();
        await fixture.ExecuteOwnerAsync("""
            CREATE FUNCTION control.p5_deny_grant_audit() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW.action='model.revoked' THEN RAISE EXCEPTION 'P5 injected audit failure'; END IF;
                RETURN NEW;
            END $$;
            CREATE CONSTRAINT TRIGGER p5_deny_grant_audit AFTER INSERT ON control.audit
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION control.p5_deny_grant_audit();
            """, ct);

        var version = BuiltInModelCatalog.MockVersionId;
        var route = Project + $"/model-entitlements/{version}";
        await Status(admin.PutAsJsonAsync(route, new
        {
            expectedRevision = 1,
            enabled = false
        }, ct),
            HttpStatusCode.InternalServerError);
        var grants = await Body(admin.GetAsync(Project + "/model-entitlements", ct));
        var unchanged = Assert.Single(grants.EnumerateArray(), row => row.GetProperty("id").GetGuid() == version);
        Assert.Equal(1, unchanged.GetProperty("revision").GetInt64());
        Assert.True(unchanged.GetProperty("effectiveEnabled").GetBoolean());
        Assert.Equal(0, await fixture.ScalarAsync<long>("""
            SELECT count(*) FROM control.audit WHERE org=@org AND project=@project AND action='model.revoked'
            """, Scope.ProjectId, ct));

        await fixture.ExecuteOwnerAsync("DROP TRIGGER p5_deny_grant_audit ON control.audit", ct);
        await Status(admin.PutAsJsonAsync(route, new
        {
            expectedRevision = 1,
            enabled = false
        }, ct),
            HttpStatusCode.NoContent);
    }

    private static object Policy(
        long revision,
        int maxActiveRuns) => new
        {
            revision,
            maxActiveRuns,
            admissionsEnabled = true,
            allowMock = true,
            allowOpenAi = false,
            allowMutations = false,
            maxRunBudgetUsd = 1m,
            defaultProvider = "mock"
        };
}
