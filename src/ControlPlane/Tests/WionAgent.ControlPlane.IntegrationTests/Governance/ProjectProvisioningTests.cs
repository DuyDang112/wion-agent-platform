using System.Net.Http.Json;
using System.Net;
using WionAgent.ControlPlane.Tests.Governance.Fixtures;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.Tests;
using Xunit;
using static WionAgent.ControlPlane.Tests.Governance.Fixtures.GovernanceTestFixture;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Governance;

[Collection(ControlPostgresCollection.Name)]
public sealed class ProjectProvisioningTests(PlatformTestPostgres postgres)
{
    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task ProvisionProject_SecondWriteFails_RollsBackDirectory()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        await fixture.ProvisionWorkerTemplatesAsync(ct);
        await fixture.ExecuteOwnerAsync("""
            CREATE FUNCTION control.p5_deny_directory_insert() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW.name='p5-provision-fault' THEN RAISE EXCEPTION 'P5 injected directory failure'; END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER p5_deny_directory_insert BEFORE INSERT ON control.project_directory
                FOR EACH ROW EXECUTE FUNCTION control.p5_deny_directory_insert();
            """, ct);

        using var client = fixture.Client();
        var id = Guid.NewGuid();
        var request = new
        {
            id,
            name = "p5-provision-fault",
            budgetUsd = 1m
        };
        await Status(
            client.PostAsJsonAsync(OrganizationRoute + "/projects", request, ct),
            HttpStatusCode.InternalServerError);
        var state = await fixture.ScalarAsync<long[]>("""
            SELECT ARRAY[
                (SELECT count(*) FROM execution.projects WHERE org=@org AND project=@project),
                (SELECT count(*) FROM execution.project_settings WHERE org=@org AND project=@project),
                (SELECT count(*) FROM control.project_directory WHERE org=@org AND project=@project),
                (SELECT count(*) FROM execution.budget_accounts WHERE org=@org AND account=@project),
                (SELECT count(*) FROM execution.worker_credentials WHERE org=@org AND project=@project),
                (SELECT count(*) FROM control.audit WHERE org=@org AND project=@project)]
            """, id, ct);
        Assert.Equal(new long[6], state);
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task ProvisionProject_DefaultsApplied_CreatesSettingsOnce()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        await fixture.ProvisionWorkerTemplatesAsync(ct);
        using var client = fixture.Client();
        var id = Guid.NewGuid();
        var request = new
        {
            id,
            name = "P5 trigger",
            budgetUsd = 1m
        };
        await Status(client.PostAsJsonAsync(OrganizationRoute + "/projects", request, ct), HttpStatusCode.Created);
        await Status(client.PostAsJsonAsync(OrganizationRoute + "/projects", request, ct), HttpStatusCode.Conflict);
        var settings = await Body(client.GetAsync(OrganizationRoute + $"/projects/{id}/settings", ct));
        Assert.Equal(1, settings.GetProperty("revision").GetInt64());
        Assert.Equal(32, settings.GetProperty("maxActiveRuns").GetInt32());
        Assert.Equal(1m, settings.GetProperty("maxRunBudgetUsd").GetDecimal());
        Assert.False(settings.GetProperty("allowOpenAi").GetBoolean());
        var created = await fixture.ScalarAsync<long[]>("""
            SELECT ARRAY[
                (SELECT count(*) FROM execution.project_settings WHERE org=@org AND project=@project),
                (SELECT count(*) FROM execution.worker_credentials WHERE org=@org AND project=@project),
                (SELECT count(*) FROM control.audit WHERE org=@org AND project=@project AND action='project.created')]
            """, id, ct);
        Assert.Equal(new long[] { 1, 4, 1 }, created);
    }
}
