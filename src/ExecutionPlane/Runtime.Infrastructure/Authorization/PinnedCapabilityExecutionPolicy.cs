using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
namespace WionAgent.Runtime.Infrastructure;

public sealed class PinnedCapabilityExecutionPolicy(RunActivityAuthorizer authorizer, PublishedCatalog catalog, bool model) : IExecutionPolicy
{
    public async Task<Result<Unit>> CheckAsync(ExecutionScope scope, Guid capabilityVersionId, bool mutation, CancellationToken ct)
    {
        if (mutation || !DynamicExecution.IsScope(scope))
            return RuntimeErrors.Fail<Unit>("execution_policy_denied", ErrorKind.Forbidden);
        var access = await authorizer.CheckAsync(scope, ct);
        if (!access.IsSuccess) return access;
        var pin = await catalog.ReadAsync(scope.Project, scope.DeploymentId, ct);
        if (pin.IsSuccess && pin.Value.Manifest.Plan is { } plan)
        {
            var node = DynamicExecution.Node(plan, scope.StepKey);
            return node is not null && (model ? node.Type == "agent" : node.InvokesTool) &&
                capabilityVersionId == (model ? pin.Value.ForStep(scope.StepKey).Manifest.ModelVersionId : node.CapabilityVersionId)
                ? Result<Unit>.Success(default) : RuntimeErrors.Fail<Unit>("execution_policy_denied", ErrorKind.Forbidden);
        }
        return RuntimeErrors.Fail<Unit>("execution_policy_denied", ErrorKind.Forbidden);
    }
}
