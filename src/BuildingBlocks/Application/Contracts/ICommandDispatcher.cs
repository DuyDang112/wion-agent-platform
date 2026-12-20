using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Application;

/// <summary>Dispatch internal application commands, not HTTP transport.</summary>
public interface ICommandDispatcher
{
    /// <summary>Resolve registered handler and enforce validation/authorization pipeline; expected errors via Result.</summary>
    Task<Result<TResult>> SendAsync<TResult>(ICommand<TResult> command, CancellationToken ct);
}
