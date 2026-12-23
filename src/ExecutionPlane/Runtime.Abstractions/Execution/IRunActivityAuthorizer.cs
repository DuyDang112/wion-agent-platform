using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions.Dynamic;

namespace WionAgent.Runtime.Abstractions;

public sealed record ActivityBinding(
    ExecutionScope Scope,
    string Namespace,
    string WorkflowId,
    string WorkflowRunId,
    string ActivityId,
    string ActivityType,
    string TaskQueue,
    bool Finalizer)
{
    public string WorkflowType { get; init; } = DynamicExecution.WorkflowType;
}

public interface IRunActivityAuthorizer
{
    /// <summary>
    /// Binds the worker's verified SDK metadata and returns context after the exact lease is committed.
    /// </summary>
    Task<Result<BoundActivityContext>> BindAsync(
        ActivityBinding binding,
        CancellationToken ct);

    Task<Result<Unit>> CheckAsync(
        ExecutionScope scope,
        CancellationToken ct);

    Task ReleaseAsync(CancellationToken ct);
}
