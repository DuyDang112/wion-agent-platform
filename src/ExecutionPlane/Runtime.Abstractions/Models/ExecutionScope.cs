using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Stable run/step correlation. Step key includes iteration path; attempt number is not business intent.</summary>
public sealed record ExecutionScope(ProjectScope Project, Guid RunId, Guid DeploymentId, string StepKey, int AttemptNo, TraceContext Trace)
{
    /// <summary>Stable logical step ID across delivery attempts.</summary>
    public Guid InvocationId { get; init; }
}
