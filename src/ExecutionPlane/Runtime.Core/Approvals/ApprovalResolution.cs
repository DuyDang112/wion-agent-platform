using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Core;

public static class ApprovalResolution
{
    /// <summary>
    /// Applies a recorded decision to the pinned approval node.
    /// </summary>
    public static StepResult ToStepResult(
        CompiledNode node,
        string decision)
    {
        var route = decision == "timeout"
            ? node.Default!
            : node.Cases.Single(branch => branch.Value == decision).Target;
        return new("completed", null, route, null);
    }
}
