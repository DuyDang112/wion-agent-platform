using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.ControlPlane.Definitions.Domain;
using WionAgent.Workflow.Serialization;
using YamlDotNet.Core;

namespace WionAgent.ControlPlane.Definitions.Features;

internal interface IImportWorkflowYamlHandler : IHandler, ICommandHandler<YamlImportRequest, AuthoringRequest>
{
}

internal sealed class ImportWorkflowYamlHandler : IImportWorkflowYamlHandler
{
    public Task<Result<AuthoringRequest>> HandleAsync(
        YamlImportRequest request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var result = new AuthoringRequest
            {
                Workflow = YamlDefinitionReader.ReadWorkflow(request.WorkflowYaml),
                Agents = request.AgentYaml.Select(YamlDefinitionReader.ReadCapability).ToArray(),
                Provider = request.Provider,
                TaskVersions = request.TaskVersions
            };

            return Task.FromResult(result.Agents.Any(agent => agent.Kind != "agent")
                ? Result<AuthoringRequest>.Failure(DraftErrors.Invalid)
                : Result<AuthoringRequest>.Success(result));
        }
        catch (Exception exception) when (exception is YamlException or InvalidDataException)
        {
            return Task.FromResult(Result<AuthoringRequest>.Failure(DefinitionErrors.YamlRejected));
        }
    }
}
