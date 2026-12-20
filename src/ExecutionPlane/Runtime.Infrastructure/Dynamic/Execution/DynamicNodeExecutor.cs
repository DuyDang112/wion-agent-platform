using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

/// <summary>Uniform step lifecycle for all worker pools. Only handler code varies.</summary>
public sealed class DynamicNodeExecutor(DynamicStepPreparation preparation, DynamicStepJournal journal)
{
    public async Task<StepResult> ExecuteAsync(DynamicNodeRequest request, ExecutionScope scope,
        Func<PreparedStep, CancellationToken, Task<StepResult>> execute, CancellationToken ct)
    {
        var prepared = await preparation.PrepareAsync(request, scope, ct);
        if (!prepared.IsSuccess)
            throw new DynamicExecutionRejectedException(prepared.Error!.Code);
        if (prepared.Value.Existing is { } existing) return existing;
        var result = await execute(prepared.Value, ct);
        var completed = await journal.CompleteAsync(scope, result, ct);
        if (!completed.IsSuccess) throw new DynamicExecutionRejectedException(completed.Error!.Code);
        return completed.Value;
    }
}

