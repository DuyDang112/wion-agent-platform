using Npgsql;
using System.Net.Http.Headers;
using System.Net;
using System.Text.Json;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.Tests;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Host;

[Collection(ControlPostgresCollection.Name)]
public sealed class DatabaseIsolationTests(PlatformTestPostgres postgres)
{
    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task GetDraft_LocalBearerAndLiveMembership_UsesExactRouteScope()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var database = await postgres.CreateEmptyAsync(deadline.Token);
        var fixture = new ControlTestDatabase(database);
        await fixture.PrepareAsync(deadline.Token);

        var tokens = ControlTestDatabase.CreateRoleTokens();
        await using var factory = fixture.OpenHost(tokens);
        using var client = factory.CreateClient();
        var a1 = ControlTestDatabase.DraftRoute(ControlTestDatabase.A1);
        var a2 = ControlTestDatabase.DraftRoute(ControlTestDatabase.A2);
        var b = ControlTestDatabase.DraftRoute(ControlTestDatabase.B);

        await Status(client.GetAsync(a1), HttpStatusCode.Unauthorized);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens["reader"]);
        await AssertNameAsync(client, a1, "A1");
        await Status(client.GetAsync(a2), HttpStatusCode.Forbidden);
        await Status(client.GetAsync(b), HttpStatusCode.Forbidden);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens["editor"]);
        await AssertNameAsync(client, a1, "A1");
        await AssertNameAsync(client, b, "B");
        await AssertNameAsync(client, a2, "A2");

        await using var owner = new NpgsqlConnection(database.Owner);
        await owner.OpenAsync(deadline.Token);
        await using var revoke = new NpgsqlCommand("""
            DELETE FROM control.project_members WHERE org=@org AND project=@project AND subject='local:editor'
            """, owner);
        revoke.Parameters.AddWithValue("org", ControlTestDatabase.B.OrganizationId);
        revoke.Parameters.AddWithValue("project", ControlTestDatabase.B.ProjectId);
        Assert.Equal(1, await revoke.ExecuteNonQueryAsync(deadline.Token));

        await Status(client.GetAsync(b), HttpStatusCode.Forbidden);
        await AssertNameAsync(client, a2, "A2");
        await Status(client.GetAsync("/readyz"), HttpStatusCode.OK);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens["operator"]);
        var scope = ControlTestDatabase.A1;
        var operations = $"/v1/organizations/{scope.OrganizationId}/projects/{scope.ProjectId}/operations";
        var snapshot = await Body(client.GetAsync(operations));
        Assert.Equal(0, snapshot.GetProperty("activeRuns").GetInt32());
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task Reset_SecondTest_PreservesHistoryAndRequiredSeeds()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        var database = await postgres.CreateEmptyAsync(ct);
        var fixture = new ControlTestDatabase(database);
        await fixture.PrepareAsync(ct);

        await using var owner = new NpgsqlConnection(database.Owner);
        await owner.OpenAsync(ct);
        await using var seed = new NpgsqlCommand("""
            INSERT INTO control.audit(org,project,id,actor,action,target_id)
            VALUES(@org,@project,@id,'fixture','draft.created',@id);
            """, owner);
        seed.Parameters.AddWithValue("org", ControlTestDatabase.A1.OrganizationId);
        seed.Parameters.AddWithValue("project", ControlTestDatabase.A1.ProjectId);
        seed.Parameters.AddWithValue("id", ControlTestDatabase.DraftId);
        await seed.ExecuteNonQueryAsync(ct);

        await fixture.ResetDraftsAsync(ct);
        await using var counts = new NpgsqlCommand("""
            SELECT (SELECT count(*) FROM control.drafts),
                   (SELECT count(*) FROM control.audit),
                   (SELECT count(*) FROM control.project_members),
                   (SELECT count(*) FROM execution.platform_model_catalog),
                   (SELECT count(*) FROM execution.deployments),
                   (SELECT count(*) FROM public."__EFMigrationsHistory")
            """, owner);
        await using (var row = await counts.ExecuteReaderAsync(ct))
        {
            Assert.True(await row.ReadAsync(ct));
            Assert.Equal(new long[] { 0, 1, 6, 2, 6, 2 }, Enumerable.Range(0, 6).Select(row.GetInt64));
        }

        await database.VerifyAsync(ct);
        await fixture.SeedDraftsAsync(ct);
        var tokens = ControlTestDatabase.CreateRoleTokens();
        await using var factory = fixture.OpenHost(tokens);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens["editor"]);
        await AssertNameAsync(client, ControlTestDatabase.DraftRoute(ControlTestDatabase.A1), "A1");
    }

    private static async Task AssertNameAsync(
        HttpClient client,
        string path,
        string name)
    {
        JsonElement result = await Body(client.GetAsync(path));
        Assert.Equal(name, result.GetProperty("draft").GetProperty("name").GetString());
    }
}
