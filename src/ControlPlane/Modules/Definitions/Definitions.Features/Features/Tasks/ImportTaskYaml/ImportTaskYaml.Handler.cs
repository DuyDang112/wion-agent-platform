using System.Text;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Serialization;
using YamlDotNet.Core;

namespace WionAgent.ControlPlane.Definitions.Features;

internal interface IImportTaskYamlHandler : IHandler, ICommandHandler<TaskYamlImport, TaskDefinition>
{
}

internal sealed class ImportTaskYamlHandler : IImportTaskYamlHandler
{
    public Task<Result<TaskDefinition>> HandleAsync(
        TaskYamlImport request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            return Task.FromResult(Result<TaskDefinition>.Success(YamlDefinitionReader.ReadTask(request.TaskYaml)));
        }
        catch (Exception exception)
            when (exception is YamlException or InvalidDataException or EncoderFallbackException)
        {
            return Task.FromResult(Result<TaskDefinition>.Failure(DefinitionErrors.YamlRejected));
        }
    }
}
