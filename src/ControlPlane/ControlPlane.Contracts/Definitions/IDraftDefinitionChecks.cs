using WionAgent.BuildingBlocks.Domain;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Contracts.Definitions;

public interface IDraftDefinitionChecks
{
    Task<Result<Unit>> CheckAgentAsync(
        CapabilityDefinition definition,
        CancellationToken cancellationToken);

    Task<Result<Unit>> CheckTaskAsync(
        TaskDefinition definition,
        CancellationToken cancellationToken);
}
