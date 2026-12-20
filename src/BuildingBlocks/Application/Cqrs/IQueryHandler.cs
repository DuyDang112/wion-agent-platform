using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Application;

/// <summary>Read-only application query handler.</summary>
public interface IQueryHandler<TQuery, TResult>
{
    /// <summary>Use authorized bounded read projections; report freshness.</summary>
    Task<Result<TResult>> HandleAsync(TQuery query, CancellationToken ct);
}
