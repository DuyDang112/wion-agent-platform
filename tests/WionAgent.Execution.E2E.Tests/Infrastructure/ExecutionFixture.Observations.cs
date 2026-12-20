using Npgsql;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Runtime.Infrastructure;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Infrastructure;

public sealed partial class ExecutionFixture
{
    internal const string Eligible = """{"orderId":"ORD-1001"}""";
    internal const string Ineligible = """{"orderId":"ORD-1002"}""";

    internal async Task<WorkflowStart> AdmitAsync(Guid deployment, decimal budget = 0.05m, string? input = null)
    {
        var result = await Tenant.Runs.AdmitDynamicAsync(Guid.NewGuid(), deployment, budget, input ?? Eligible, default);
        Assert.True(result.IsSuccess, result.Error?.Code);
        return result.Value;
    }

    internal Task<RunSnapshot> TerminalAsync(Guid run) =>
        EventuallyAsync(async () =>
        {
            var snapshot = await Tenant.Runs.InspectAsync(run, default);
            return snapshot is not null && snapshot.Status is not ("accepted" or "running" or "cancel_requested")
                ? snapshot : null;
        });

    internal Task<ApprovalProjection> PendingApprovalAsync(Guid run) =>
        EventuallyAsync(async () => (await Tenant.Approvals.ReadAsync(run, default)).SingleOrDefault(r => r.State == "pending"));

    internal async Task<long> DispatchingAsync(Guid run)
    {
        await using var c = await _admin.OpenConnectionAsync();
        await using var cmd = new NpgsqlCommand("""
            SELECT count(*) FROM execution.model_calls WHERE org=@org AND project=@project AND run_id=@run AND state='Dispatching'
            """, c);
        cmd.Parameters.AddWithValue("org", Tenant.Scope.OrganizationId);
        cmd.Parameters.AddWithValue("project", Tenant.Scope.ProjectId);
        cmd.Parameters.AddWithValue("run", run);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    internal async Task<T> EventuallyAsync<T>(Func<Task<T?>> observe, int seconds = 75) where T : class
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        try
        {
            while (!timeout.IsCancellationRequested)
            {
                if (await observe() is { } value) return value;
                await Task.Delay(200, timeout.Token);
            }
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        throw new TimeoutException("Expected execution observation not reached. Worker diagnostics:\n" +
            string.Join("\n", _workers.Select(x => x.Key + ": " + x.Value.Diagnostics)));
    }

    internal static void AssertAccounting(RunSnapshot actual, string status, long calls, decimal spent, decimal held = 0)
    {
        Assert.Equal(status, actual.Status);
        Assert.Equal(calls, actual.ModelCalls);
        Assert.Equal(spent, actual.Spent);
        Assert.Equal(held, actual.Reserved);
    }
}
