using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Application;

/// <summary>Application command handler; expected failures use Result.</summary>
public interface ICommandHandler<TCommand, TResult>
{
    /// <summary>Validate and execute one command; honor cancellation before durable acceptance.</summary>
    Task<Result<TResult>> HandleAsync(TCommand command, CancellationToken ct);
}
