using WionAgent.BuildingBlocks.Domain;
namespace WionAgent.Runtime.Abstractions;

public interface IPinnedAgentExecutionReader
{
    /// <summary>Resolve exact active step pins and admitted input; no external I/O authority is granted.</summary>
    Task<Result<PinnedAgentExecution>> GetAsync(ExecutionScope scope, CancellationToken ct);
}
