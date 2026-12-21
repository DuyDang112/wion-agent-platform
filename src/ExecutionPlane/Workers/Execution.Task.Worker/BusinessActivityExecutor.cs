using Microsoft.Extensions.DependencyInjection;
using WionAgent.Business.Sdk;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Runtime.Temporal;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Execution.TaskWorker;

internal sealed class BusinessActivityExecutor(IServiceProvider services, IRunJsonArtifacts artifacts)
{
    public async Task<StepResult> ExecuteAsync(PreparedStep step, ExecutionScope scope, CancellationToken ct)
    {
        var descriptor = step.Capability!;
        var handler = services.GetKeyedService<IRegisteredBusinessActivity>(descriptor.HandlerKey);
        if (handler is null || DefinitionContent.Pin(handler.Definition) != DefinitionContent.Pin(descriptor))
            return new("failed", null, null, "activity_handler_pin_denied");
        var input = await artifacts.ReadAsync(scope, step.Input, ct);
        if (!input.IsSuccess) return ActivityScope.Rejected(input.Error!);
        var result = await handler.ExecuteAsync(new(scope, step.Node.CapabilityVersionId!.Value), input.Value, ct);
        if (!result.IsSuccess) return ActivityScope.Rejected(result.Error!);
        if (!JsonPayload.IsValid(result.Value) || !BoundedObjectSchema.Validate(result.Value, descriptor.OutputSchema))
            return new("failed", null, null, "activity_output_schema");
        var saved = await artifacts.SaveAsync(scope, ExecutionIdentity.StepOutput(scope), result.Value, ct);
        return saved.IsSuccess ? new("completed", saved.Value, null, null) : ActivityScope.Rejected(saved.Error!);
    }
}
