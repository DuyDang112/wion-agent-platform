using Microsoft.Extensions.DependencyInjection;
using WionAgent.Runtime.Abstractions.Operations;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.BuildingBlocks.Domain;
using Npgsql;
using Temporalio.Client;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Temporal;
namespace WionAgent.DurableDispatch.Worker;

// TODO(8): split hosts, instrument projection lag, add cluster throttling and operational alerts.
/// <summary>Small bounded outbox + projection loop. Separate from deterministic workflow code.</summary>
public sealed class DurableDispatchService(IServiceScopeFactory scopes, ILogger<DurableDispatchService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var client = await TemporalHost.ConnectAsync();
                while (!stoppingToken.IsCancellationRequested)
                {
                    await using var discovery = scopes.CreateAsyncScope();
                    var identity = discovery.ServiceProvider.GetRequiredService<ExecutionHostIdentity>();
                    var assignments = await identity.DiscoverAsync(discovery.ServiceProvider.GetRequiredService<NpgsqlDataSource>(), stoppingToken);
                    await Parallel.ForEachAsync(assignments,
                        new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = stoppingToken },
                        async (project, token) => await DispatchProjectAsync(client, project, token));
                    ExecutionTelemetry.CycleSucceeded(assignments.Length);
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                ExecutionTelemetry.CycleFailed(); ExecutionTelemetry.Record("assignment_error");
                logger.LogWarning("Dispatch loop deferred {Type}", ex.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }
    }

    private async Task DispatchProjectAsync(TemporalClient client, ProjectScope project, CancellationToken stoppingToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ProjectScopeSelection>().Bind(project);
        var outbox = scope.ServiceProvider.GetRequiredService<PostgresOutbox>();
        var runs = scope.ServiceProvider.GetRequiredService<PostgresRunStore>();
        var env = scope.ServiceProvider.GetRequiredService<ExecutionEnvironment>();
        var engine = new TemporalWorkflowEngine(client, runs);
        for (var i = 0; i < 16; i++)
        {
            var lease = await outbox.ClaimAsync(stoppingToken);
            if (lease is null) break;
            if (lease.DeliveryExpired) { await outbox.RetryAsync(lease, "delivery_window_elapsed", stoppingToken); continue; }
            try
            {
                using var rpc = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                rpc.CancelAfter(TimeSpan.FromSeconds(10));
                if (lease.Kind == "start")
                {
                    var admitted = await runs.GetAdmittedAsync(env.Scope, lease.RunId, rpc.Token);
                    if (admitted is null) throw new InvalidOperationException("admission_missing");
                    var sent = await engine.StartAsync(admitted.Start, rpc.Token);
                    if (!sent.IsSuccess) await outbox.RetryAsync(lease, sent.Error!.Code, stoppingToken);
                    else await outbox.AckAsync(lease, sent.Value.TemporalRunId, stoppingToken);
                }
                else if (lease.Kind is "approval_signal" or "approval_update")
                {
                    var notice = await outbox.ReadApprovalNoticeAsync(lease, rpc.Token)
                        ?? throw new InvalidOperationException("approval_notice_missing");
                    var notified = await engine.NotifyApprovalAsync(env.Scope, lease.RunId, notice,
                        lease.Kind == "approval_update", rpc.Token);
                    if (notified.IsSuccess) await outbox.AckAsync(lease, null, stoppingToken);
                    else await outbox.RetryAsync(lease, notified.Error!.Code, stoppingToken);
                }
                else
                {
                    var canceled = await engine.RequestCancellationAsync(env.Scope, lease.RunId, lease.CommandId, rpc.Token);
                    if (canceled.IsSuccess) await outbox.AckAsync(lease, null, stoppingToken);
                    else await outbox.RetryAsync(lease, canceled.Error!.Code, stoppingToken);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning("Outbox deferred {Type}", ex.GetType().Name);
                await outbox.RetryAsync(lease, ex.GetType().Name, stoppingToken);
            }
        }
        foreach (var p in await outbox.CandidatesAsync(stoppingToken))
        {
            try
            {
                using var rpc = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                rpc.CancelAfter(TimeSpan.FromSeconds(5));
                var read = await engine.InspectAsync(env.Scope, p.RunId, rpc.Token);
                if (read.IsSuccess) await outbox.ObserveTerminalAsync(p, read.Value, rpc.Token);
                else await outbox.MarkCheckedAsync(p, rpc.Token);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            { logger.LogWarning("Projection deferred {Type}", ex.GetType().Name); await outbox.MarkCheckedAsync(p, stoppingToken); }
        }
    }
}
