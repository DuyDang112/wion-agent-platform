using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Pure graph validation before publication.</summary>
public interface IWorkflowGraphValidator
{
    /// <summary>Ensure one start, unique nodes, reachable end, valid routes/joins and bounded execution; reject cycles until explicit iteration support.</summary>
    IReadOnlyList<Error> Validate(WorkflowTemplate template);
}
