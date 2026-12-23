using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Abstractions.Operations;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.DurableDispatch.Worker;

internal delegate Task<Func<IWorkflowAdmissionReader, IWorkflowEngine>> ConnectWorkflowEngines();

/// <summary>
/// Delivers ordered outbox commands and projects terminal state from mapped executions.
/// </summary>
public sealed class DurableDispatchService : BackgroundService
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<DurableDispatchService> _logger;
    private readonly ConnectWorkflowEngines _connect;

    public DurableDispatchService(
        IServiceScopeFactory scopes,
        ILogger<DurableDispatchService> logger) : this(scopes, logger, TemporalDispatchComposition.ConnectAsync)
    {
    }

    internal DurableDispatchService(
        IServiceScopeFactory scopes,
        ILogger<DurableDispatchService> logger,
        ConnectWorkflowEngines connect)
    {
        _scopes = scopes;
        _logger = logger;
        _connect = connect;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var createEngine = await _connect();
                while (!stoppingToken.IsCancellationRequested)
                {
                    await using var discovery = _scopes.CreateAsyncScope();
                    var identity = discovery.ServiceProvider.GetRequiredService<ExecutionHostIdentity>();
                    var db = discovery.ServiceProvider.GetRequiredService<NpgsqlDataSource>();
                    var assignments = await identity.DiscoverAsync(db, stoppingToken);
                    await Parallel.ForEachAsync(
                        assignments,
                        new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = stoppingToken },
                        async (project, token) => await DispatchProjectAsync(project, createEngine, token));
                    ExecutionTelemetry.CycleSucceeded(assignments.Length);
                    await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                ExecutionTelemetry.CycleFailed();
                ExecutionTelemetry.Record("assignment_error");
                _logger.LogWarning("Dispatch loop deferred {Type}", ex.GetType().Name);
                await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
            }
        }
    }

    internal async Task DispatchProjectAsync(
        ProjectScope project,
        Func<IWorkflowAdmissionReader, IWorkflowEngine> createEngine,
        CancellationToken stoppingToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ProjectScopeSelection>().Bind(project);
        var outbox = scope.ServiceProvider.GetRequiredService<PostgresOutbox>();
        var admission = scope.ServiceProvider.GetRequiredService<IWorkflowAdmissionReader>();
        var environment = scope.ServiceProvider.GetRequiredService<ExecutionEnvironment>();
        var engine = createEngine(admission);

        for (var i = 0; i < 16; i++)
        {
            var lease = await outbox.ClaimAsync(stoppingToken);
            if (lease is null)
            {
                break;
            }

            await DeliverAsync(outbox, admission, engine, environment.Scope, lease, stoppingToken);
        }

        await ProjectTerminalAsync(outbox, engine, environment.Scope, stoppingToken);
    }

    private async Task DeliverAsync(
        PostgresOutbox outbox,
        IWorkflowAdmissionReader admission,
        IWorkflowEngine engine,
        ProjectScope project,
        OutboxLease lease,
        CancellationToken stoppingToken)
    {
        if (lease.DeliveryExpired)
        {
            await outbox.RetryAsync(lease, "delivery_window_elapsed", stoppingToken);
            return;
        }

        try
        {
            using var rpc = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            rpc.CancelAfter(TimeSpan.FromSeconds(10));
            if (lease.Kind == "start")
            {
                var admitted = await admission.GetAdmittedAsync(project, lease.RunId, rpc.Token)
                    ?? throw new InvalidOperationException("admission_missing");
                var sent = await engine.StartAsync(admitted.Start, rpc.Token);
                if (sent.IsSuccess)
                {
                    await outbox.AckAsync(lease, sent.Value.TemporalRunId, stoppingToken);
                }
                else
                {
                    await outbox.RetryAsync(lease, sent.Error!.Code, stoppingToken);
                }

                return;
            }

            var delivery = await DeliverCommandAsync(outbox, engine, project, lease, rpc.Token);
            if (delivery.IsSuccess)
            {
                await outbox.AckAsync(lease, null, stoppingToken);
            }
            else
            {
                await outbox.RetryAsync(lease, delivery.Error!.Code, stoppingToken);
            }
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogWarning("Outbox deferred {Type}", ex.GetType().Name);
            await outbox.RetryAsync(lease, ex.GetType().Name, stoppingToken);
        }
    }

    private static async Task<Result<Unit>> DeliverCommandAsync(
        PostgresOutbox outbox,
        IWorkflowEngine engine,
        ProjectScope project,
        OutboxLease lease,
        CancellationToken ct)
    {
        if (lease.Kind is "approval_signal" or "approval_update")
        {
            var notice = await outbox.ReadApprovalNoticeAsync(lease, ct)
                ?? throw new InvalidOperationException("approval_notice_missing");
            return await engine.NotifyApprovalAsync(
                project,
                lease.RunId,
                notice,
                lease.Kind == "approval_update",
                ct);
        }

        return await engine.RequestCancellationAsync(project, lease.RunId, lease.CommandId, ct);
    }

    private async Task ProjectTerminalAsync(
        PostgresOutbox outbox,
        IWorkflowEngine engine,
        ProjectScope project,
        CancellationToken stoppingToken)
    {
        foreach (var candidate in await outbox.CandidatesAsync(stoppingToken))
        {
            try
            {
                using var rpc = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                rpc.CancelAfter(TimeSpan.FromSeconds(5));
                var observed = await engine.InspectAsync(project, candidate.RunId, rpc.Token);
                if (observed.IsSuccess)
                {
                    await outbox.ObserveTerminalAsync(candidate, observed.Value, stoppingToken);
                }
                else
                {
                    await outbox.MarkCheckedAsync(candidate, stoppingToken);
                }
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _logger.LogWarning("Projection deferred {Type}", ex.GetType().Name);
                await outbox.MarkCheckedAsync(candidate, stoppingToken);
            }
        }
    }
}
