using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.MAF;

/// <summary>Bounded per-process and per-project concurrency. Distributed RPM/TPM quotas are separate.</summary>
public sealed class LocalCapacityLimiter : IExecutionCapacityLimiter, IDisposable
{
    private readonly SemaphoreSlim slots;
    private readonly int perProject;
    private readonly Dictionary<ProjectScope, TenantSlots> tenants = [];
    private readonly object gate = new();

    public LocalCapacityLimiter(int concurrency = 4, int? projectConcurrency = null)
    {
        if (concurrency is < 1 or > 128 || projectConcurrency is < 1 || projectConcurrency > concurrency)
            throw new ArgumentOutOfRangeException(nameof(concurrency));
        slots = new(concurrency, concurrency);
        perProject = projectConcurrency ?? concurrency;
    }

    public async Task<Result<IAsyncDisposable>> AcquireAsync(ExecutionScope scope, string pool, CancellationToken ct)
    {
        TenantSlots tenant;
        lock (gate)
        {
            if (!tenants.TryGetValue(scope.Project, out tenant!))
                tenants.Add(scope.Project, tenant = new(perProject));
            tenant.References++;
        }
        bool local = false, global = false, issued = false;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            await tenant.Slots.WaitAsync(limit.Token);
            local = true;
            await slots.WaitAsync(limit.Token);
            global = true;
            var result = new Slot(this, scope.Project, tenant);
            issued = true;
            return Result<IAsyncDisposable>.Success(result);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return RuntimeErrors.Fail<IAsyncDisposable>("model_capacity_exhausted", ErrorKind.Unavailable);
        }
        finally
        {
            if (!issued) Release(scope.Project, tenant, local, global);
        }
    }

    private void Release(ProjectScope project, TenantSlots tenant, bool local, bool global)
    {
        if (global) slots.Release();
        if (local) tenant.Slots.Release();
        lock (gate)
        {
            if (--tenant.References == 0)
            {
                tenants.Remove(project);
                tenant.Slots.Dispose();
            }
        }
    }

    public void Dispose() => slots.Dispose();

    private sealed class TenantSlots(int capacity)
    {
        internal SemaphoreSlim Slots { get; } = new(capacity, capacity);
        internal int References;
    }

    private sealed class Slot(LocalCapacityLimiter owner, ProjectScope project, TenantSlots tenant) : IAsyncDisposable
    {
        private int released;
        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref released, 1) == 0) owner.Release(project, tenant, true, true);
            return ValueTask.CompletedTask;
        }
    }
}
