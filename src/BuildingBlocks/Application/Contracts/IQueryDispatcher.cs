using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Application;

/// <summary>Dispatch authorized internal read queries.</summary>
public interface IQueryDispatcher
{
    /// <summary>Resolve registered query handler; no transaction mutation or unscoped read.</summary>
    Task<Result<TResult>> SendAsync<TResult>(IQuery<TResult> query, CancellationToken ct);
}
