using Microsoft.Extensions.DependencyInjection;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Business.Sdk;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Execution.TaskWorker;

internal sealed class BusinessActivityExecutor(IServiceProvider services, IRunJsonArtifacts artifacts) : ITaskExecutor
{
    public async Task<Result<TaskExecutionResult>> ExecuteAsync(PinnedTaskDefinition task,
        TaskExecutionRequest request, string input, CancellationToken ct)
    {
        var handler = services.GetKeyedService<IRegisteredBusinessActivity>(task.Capability.HandlerKey);
        if (handler is null || DefinitionContent.Pin(handler.Definition) != (task.VersionId, task.Digest))
            return RuntimeErrors.Fail<TaskExecutionResult>("activity_handler_pin_denied", ErrorKind.Forbidden);
        var result = await handler.ExecuteAsync(new(request.Scope, task.VersionId), input, ct);
        if (!result.IsSuccess) return Result<TaskExecutionResult>.Failure(result.Error!);
        if (!JsonPayload.IsValid(result.Value) || !BoundedObjectSchema.Validate(result.Value, task.Capability.OutputSchema))
            return RuntimeErrors.Fail<TaskExecutionResult>("activity_output_schema");
        var saved = await artifacts.SaveAsync(request.Scope, ExecutionIdentity.StepOutput(request.Scope), result.Value, ct);
        return saved.IsSuccess ? Result<TaskExecutionResult>.Success(new(saved.Value))
            : Result<TaskExecutionResult>.Failure(saved.Error!);
    }
}
