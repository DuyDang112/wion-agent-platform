using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Core;

public static class RunCompletion
{
    public static bool IsAtEnd(
        string state,
        string? cursor,
        CompiledNode endNode) =>
        state is "accepted" or "running" && cursor == endNode.Id;

    /// <summary>
    /// Builds the terminal run and step results for the output the finalizer has verified.
    /// </summary>
    public static (WorkflowExecutionResult Run, StepResult Step) Create(
        Guid runId,
        string? outcome,
        ArtifactReference output)
    {
        var run = new WorkflowExecutionResult(runId, "completed", output, null)
        {
            Outcome = outcome
        };
        var step = new StepResult("completed", output, null, null);
        return (run, step);
    }
}
