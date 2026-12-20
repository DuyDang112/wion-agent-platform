using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Transaction-bound write operations; raw parameterized SQL.</summary>
public interface ISqlSession
{
    /// <summary>Execute in existing scoped transaction and return affected rows; never auto-commit.</summary>
    Task<int> ExecuteAsync(SqlCommandSpec command, CancellationToken ct);

    /// <summary>Read a scalar in same transaction when required for locking/CAS.</summary>
    Task<T?> ScalarAsync<T>(SqlCommandSpec command, CancellationToken ct);
}
