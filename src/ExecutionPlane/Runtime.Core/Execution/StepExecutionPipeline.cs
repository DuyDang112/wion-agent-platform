using System.Text.Json.Serialization;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;

namespace WionAgent.Runtime.Core;

/// <summary>
/// Holds an execution outcome and any pure output awaiting the atomic step commit.
/// </summary>
public sealed class StepExecutionOutcome(
    StepResult result,
    string? pureOutputJson = null)
{
    public StepResult Result { get; } = result;

    [JsonIgnore]
    public string? PureOutputJson { get; } = pureOutputJson;

    public static StepExecutionOutcome Rejected(Error error) =>
        new(new(
            error.Kind == ErrorKind.UnknownOutcome ? "needs_reconciliation" : "failed",
            null,
            null,
            error.Code));
}

/// <summary>
/// Coordinates preparation, receipt replay, execution, and commit for task, agent, and switch steps.
/// </summary>
public sealed class StepExecutionPipeline(
    IStepPreparation preparation,
    IStepCompletion journal)
{
    public async Task<StepResult> ExecuteAsync(
        DynamicNodeRequest request,
        ExecutionScope scope,
        Func<PreparedStep, CancellationToken, Task<StepExecutionOutcome>> execute,
        CancellationToken ct)
    {
        var prepared = await preparation
            .PrepareAsync(request, scope, ct);
        if (!prepared.IsSuccess)
        {
            throw new DynamicExecutionRejectedException(prepared.Error!.Code);
        }

        var step = prepared.Value;
        if (step.Existing is { } existing)
        {
            return existing;
        }

        var outcome = await execute(step, ct);
        var task = step.Task is { IsSuccess: true } ready ? ready.Value : null;
        var committed = await journal
            .CompleteAsync(scope, outcome.Result, ct, task, outcome.PureOutputJson);
        if (!committed.IsSuccess)
        {
            throw new DynamicExecutionRejectedException(committed.Error!.Code);
        }

        return committed.Value;
    }
}
