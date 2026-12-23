using Npgsql;
using WionAgent.ControlPlane.Tests.Infrastructure;
using static WionAgent.ControlPlane.Tests.Deployment.Fixtures.PublicationFixture;

namespace WionAgent.ControlPlane.Tests.Deployment.Fixtures;

internal static class PublicationBarrier
{
    internal static async Task HoldAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        CancellationToken cancellationToken)
    {
        await using var gate = Command(connection,
            "SELECT org FROM control.organizations WHERE org=@org FOR NO KEY UPDATE", transaction);
        await gate.ExecuteScalarAsync(cancellationToken);
    }

    internal static async Task WaitForPublishersAsync(
        PublicationFixture fixture,
        string queryPattern,
        int expected,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        await using var connection = await fixture.OpenOwnerAsync(timeout.Token);
        await using var waiting = Command(connection, """
            SELECT count(*) FROM pg_stat_activity WHERE datname=current_database() AND usename='wion_control'
                AND query LIKE @query AND cardinality(pg_blocking_pids(pid))>0
            """);
        waiting.Parameters.AddWithValue("query", queryPattern);
        using var tick = new PeriodicTimer(TimeSpan.FromMilliseconds(25));
        while (await tick.WaitForNextTickAsync(timeout.Token))
        {
            if ((long)(await waiting.ExecuteScalarAsync(timeout.Token))! == expected)
            {
                return;
            }
        }
    }
}
