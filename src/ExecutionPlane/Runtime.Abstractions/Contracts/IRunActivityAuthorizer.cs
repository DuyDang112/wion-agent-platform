using WionAgent.BuildingBlocks.Domain;
namespace WionAgent.Runtime.Abstractions;

public sealed record ActivityBinding(ExecutionScope Scope, string Namespace, string WorkflowId, string WorkflowRunId,
    string ActivityId, string ActivityType, string TaskQueue, bool Finalizer);
public interface IRunActivityAuthorizer
{
    /// <summary>Called only by the worker ActivityScope against actual SDK context.</summary>
    Task<Result<Unit>> BindAsync(ActivityBinding binding, CancellationToken ct);
    Task<Result<Unit>> CheckAsync(ExecutionScope scope, CancellationToken ct);
    Task ReleaseAsync(CancellationToken ct);
}
