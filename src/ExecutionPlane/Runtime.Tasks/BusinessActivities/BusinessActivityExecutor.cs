using Microsoft.Extensions.DependencyInjection;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Business.Sdk;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Tasks;

public sealed class BusinessActivityExecutor(
    IServiceProvider services,
    IRunJsonArtifacts artifacts) : ITaskExecutor
{
    public async Task<Result<TaskExecutionResult>> ExecuteAsync(
        PreparedTask task,
        CancellationToken ct)
    {
        var pin = task.Pin;
        var scope = task.Request.Scope;
        var handler = services.GetKeyedService<IRegisteredBusinessActivity>(pin.Capability.HandlerKey);
        if (handler is null || DefinitionContent.Pin(handler.Definition) != (pin.VersionId, pin.Digest))
        {
            return RuntimeErrors.Fail<TaskExecutionResult>("activity_handler_pin_denied", ErrorKind.Forbidden);
        }

        var result = await handler.ExecuteAsync(new(scope, pin.VersionId), task.InputJson, ct);
        if (!result.IsSuccess)
        {
            return Result<TaskExecutionResult>.Failure(result.Error!);
        }

        if (!JsonPayload.IsValid(result.Value) || !BoundedObjectSchema.Validate(result.Value, pin.Capability.OutputSchema))
        {
            return RuntimeErrors.Fail<TaskExecutionResult>("activity_output_schema");
        }

        var saved = await artifacts.SaveAsync(scope, ExecutionIdentity.StepOutput(scope), result.Value, ct);
        return saved.IsSuccess ? Result<TaskExecutionResult>.Success(new(saved.Value))
            : Result<TaskExecutionResult>.Failure(saved.Error!);
    }
}
