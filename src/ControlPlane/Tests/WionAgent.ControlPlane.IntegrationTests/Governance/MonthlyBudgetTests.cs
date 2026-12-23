using Npgsql;
using System.Net.Http.Json;
using System.Net;
using WionAgent.ControlPlane.Tests.Governance.Fixtures;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.Tests;
using WionAgent.Runtime.Abstractions;
using Xunit;
using static WionAgent.ControlPlane.Tests.Governance.Fixtures.GovernanceTestFixture;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Governance;

[Collection(ControlPostgresCollection.Name)]
public sealed class MonthlyBudgetTests(PlatformTestPostgres postgres)
{
    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task LowerLimit_ConcurrentReservation_PreservesBudgetInvariant()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var ct = deadline.Token;
        await using var fixture = await StartAsync(postgres, ct);
        using var admin = fixture.Client();
        var reservation = await ModelReservationProbe.PrepareAsync(fixture, admin, ct);
        var utc = DateTime.UtcNow;
        var month = new DateOnly(utc.Year, utc.Month, 1);
        var route = Project + "/finops/monthly";
        await Status(admin.PutAsJsonAsync(route, new
        {
            month,
            limitUsd = 1m,
            expectedRevision = 0
        }, ct),
            HttpStatusCode.NoContent);

        await using var gate = await InstallGateAsync(fixture, ct);
        var claim = reservation.ClaimAsync(ct);
        Task<HttpResponseMessage> lower;
        try
        {
            await WaitForAsync(gate, """
                SELECT EXISTS(SELECT 1 FROM pg_locks WHERE locktype='advisory' AND NOT granted AND objid=853017)
                """, ct);
            lower = admin.PutAsJsonAsync(route, new
            {
                month,
                limitUsd = 0m,
                expectedRevision = 1
            }, ct);
            await WaitForAsync(gate, """
                SELECT EXISTS(SELECT 1 FROM pg_stat_activity WHERE datname=current_database()
                    AND pid<>pg_backend_pid() AND wait_event_type='Lock' AND query LIKE '%FOR UPDATE%'
                    AND query LIKE '%FROM execution.budget_accounts%')
                """, ct);
        }
        finally
        {
            await using var release = new NpgsqlCommand("SELECT pg_advisory_unlock(853017)", gate);
            await release.ExecuteNonQueryAsync(CancellationToken.None);
        }

        var reservationResult = await claim;
        Assert.True(reservationResult.IsSuccess, reservationResult.Error?.Code);
        Assert.IsType<SendGranted>(reservationResult.Value);
        await Status(lower, HttpStatusCode.Conflict);
        await AssertBalancesAsync(fixture, admin, reservation.Quote.MaximumUsd, ct);
    }

    private static async Task<NpgsqlConnection> InstallGateAsync(
        GovernanceTestFixture fixture,
        CancellationToken cancellationToken)
    {
        await fixture.ExecuteOwnerAsync("""
            CREATE FUNCTION execution.p5_pause_ledger_commit() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                PERFORM pg_advisory_xact_lock(853017);
                RETURN NEW;
            END $$;
            CREATE CONSTRAINT TRIGGER p5_pause_ledger_commit AFTER INSERT ON execution.usage_ledger
                DEFERRABLE INITIALLY DEFERRED FOR EACH ROW EXECUTE FUNCTION execution.p5_pause_ledger_commit();
            """, cancellationToken);
        var connection = await fixture.OpenOwnerAsync(cancellationToken);
        await using var take = new NpgsqlCommand("SELECT pg_advisory_lock(853017)", connection);
        await take.ExecuteNonQueryAsync(cancellationToken);
        return connection;
    }

    private static async Task WaitForAsync(
        NpgsqlConnection connection,
        string sql,
        CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        await using var command = new NpgsqlCommand(sql, connection);
        while (await command.ExecuteScalarAsync(deadline.Token) is false)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(25), deadline.Token);
        }
    }

    private static async Task AssertBalancesAsync(
        GovernanceTestFixture fixture,
        HttpClient client,
        decimal reserved,
        CancellationToken cancellationToken)
    {
        var cap = await Body(client.GetAsync(Project + "/finops/monthly", cancellationToken));
        Assert.Equal(1m, cap.GetProperty("limitUsd").GetDecimal());
        Assert.Equal(1, cap.GetProperty("revision").GetInt64());
        Assert.Equal(reserved, cap.GetProperty("reservedUsd").GetDecimal());
        Assert.Equal(0m, cap.GetProperty("spentUsd").GetDecimal());
        var ledger = await fixture.ScalarAsync<decimal[]>("""
            SELECT ARRAY[
                (SELECT reserved_usd FROM execution.budget_accounts WHERE org=@org AND kind='org' AND account=@org),
                (SELECT reserved_usd FROM execution.budget_accounts WHERE org=@org AND kind='project' AND account=@project),
                (SELECT count(*) FROM execution.usage_ledger WHERE org=@org AND project=@project AND event_type='reserve'),
                (SELECT sum(reserved_delta) FROM execution.usage_ledger
                    WHERE org=@org AND project=@project AND event_type='reserve'),
                (SELECT reserved_usd FROM execution.runs WHERE org=@org AND project=@project),
                (SELECT reserved_usd FROM execution.model_calls WHERE org=@org AND project=@project
                    AND state='Dispatching' AND accounting='reserved')]
            """, Scope.ProjectId, cancellationToken);
        Assert.Equal(new[] { reserved, reserved, 1m, reserved, reserved, reserved }, ledger);
    }
}
