using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>Shared transaction boundary for parameterized writes.</summary>
public interface ITransactionRunner
{
    /// <summary>Set tenant context transaction-locally; commit success only, roll back failure/exception; never invoke network calls in callback.</summary>
    Task<Result<T>> RunAsync<T>(ProjectScope scope, Func<ISqlSession, CancellationToken, Task<Result<T>>> work, CancellationToken ct);
}
