using System.Text;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Serialization;
using YamlDotNet.Core;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Features;

internal interface IImportHttpConnectionYamlHandler : IHandler
{
    Task<Result<HttpConnectionDefinition>> HandleAsync(
        HttpConnectionYamlImport request,
        CancellationToken cancellationToken);
}

internal sealed class ImportHttpConnectionYamlHandler : IImportHttpConnectionYamlHandler
{
    public Task<Result<HttpConnectionDefinition>> HandleAsync(
        HttpConnectionYamlImport request,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            var definition = YamlDefinitionReader.ReadHttpConnection(request.ConnectionYaml);
            return Task.FromResult(Result<HttpConnectionDefinition>.Success(definition));
        }
        catch (Exception exception)
            when (exception is YamlException or InvalidDataException or EncoderFallbackException)
        {
            return Task.FromResult(Result<HttpConnectionDefinition>.Failure(
                new Error("yaml_rejected", "YAML rejected.", ErrorKind.Validation)));
        }
    }
}
