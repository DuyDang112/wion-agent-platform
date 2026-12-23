using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

internal sealed class PinnedTaskReader(NpgsqlDataSource db, PublishedCatalog catalog, RunActivityAuthorizer authority)
    : IPinnedTaskReader
{
    public async Task<Result<PinnedTaskDefinition>> GetAsync(ExecutionScope scope, Guid taskVersionId, CancellationToken ct)
    {
        await using var connection = await Db.OpenAsync(db, scope.Project, ct);
        if (!await authority.CheckDbAsync(connection, null, scope, ct))
            return Denied();

        var published = await catalog.ReadAsync(connection, null, scope.Project, scope.DeploymentId, ct);
        var node = published.IsSuccess ? DynamicExecution.Node(published.Value.Manifest.Plan, scope.StepKey) : null;
        if (node is not { CapabilityVersionId: { } version, CapabilityDigest: { } digest } || version != taskVersionId)
            return Denied();

        var kind = (node.Type, authority.BoundActivityType) switch
        {
            ("activity", DynamicExecution.BusinessActivity) => node.TaskKind ?? TaskKind.Custom,
            ("tool", DynamicExecution.ToolActivity) => node.TaskKind ?? TaskKind.LegacyTool,
            _ => (TaskKind?)null
        };
        if (kind is null ||
            await DynamicStepRows.GetPreparedInputAsync(connection, null, scope, ct) is not { } input ||
            await CapabilityReader.ReadAsync(connection, null, scope.Project, node, ct) is not { } capability)
            return Denied();
        if (capability.TaskSpec is not null &&
            !await DeclarativeTaskStore.AllowsAsync(connection, null, scope.Project, version, capability, ct))
        {
            var prior = capability.TaskSpec.Http is null ? null : await ToolCallStore.ReadAsync(connection, null, scope, ct);
            if (prior is null || prior.Invocation != scope.InvocationId || prior.Capability != version ||
                prior.InputDigest != input.Sha256 || prior.Handler != capability.HandlerKey || prior.RequestFingerprint is null)
                return Denied();
        }

        return Result<PinnedTaskDefinition>.Success(new(version, digest, kind.Value, capability, input));
    }

    private static Result<PinnedTaskDefinition> Denied() =>
        RuntimeErrors.Fail<PinnedTaskDefinition>("task_pin_denied", ErrorKind.Forbidden);
}
