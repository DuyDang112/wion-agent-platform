using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Deployment.Features;

public sealed record CompilationPreview(
    Guid WorkflowVersionId,
    string CompilerVersion,
    int Nodes,
    int ModelCallLimit,
    decimal BudgetLimit)
{
    internal static CompilationPreview From(CompiledWorkflowPlan plan) =>
        new(plan.WorkflowVersionId, plan.CompilerVersion, plan.Nodes.Length, plan.MaxModelCalls, plan.MaxCostUsd);
}

public sealed record PublicationResult(Guid DeploymentId);

public sealed record RevisionRequest(long ExpectedRevision);
