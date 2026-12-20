using WionAgent.BuildingBlocks.Domain;
using WionAgent.Workflow.Definitions;
namespace WionAgent.Runtime.Abstractions;

public sealed record PinnedAgentExecution(PinnedModelRoute Route, AgentExecutionSchemas Schemas, ArtifactReference Input)
{
    public AgentProfile? Profile { get; init; }
    public PinnedAgentFunction? Function { get; init; }
}
