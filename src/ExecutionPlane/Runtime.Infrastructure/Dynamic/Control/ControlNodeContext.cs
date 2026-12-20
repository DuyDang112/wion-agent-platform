using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.BuildingBlocks.Domain;
using Npgsql;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

internal sealed record ControlNodeContext(CompiledWorkflowPlan Plan, CompiledNode Node, ArtifactReference Input,
    StepRow? Existing);

/// <summary>Shared transaction check: exact admission, current fence and graph cursor.</summary>
internal sealed class ControlNodeReader(PublishedCatalog catalog, RunActivityAuthorizer auth)
{
    internal async Task<ControlNodeContext> ReadAsync(NpgsqlConnection c, NpgsqlTransaction tx, DynamicNodeRequest request,
        ExecutionScope scope, CancellationToken ct)
    {
        var run = await DynamicStepRows.LockRunAsync(c, tx, scope, ct);
        if (run is not { } current || current.State is not ("accepted" or "running") ||
            current.StartJson != PublishedCatalog.Encode(request.Start) || request.NodeId != scope.StepKey ||
            !await auth.CheckDbAsync(c, tx, scope, ct))
            throw new DynamicExecutionRejectedException("control_scope_denied");

        var pin = await catalog.ReadAsync(c, tx, scope.Project, scope.DeploymentId, ct);
        var plan = pin.IsSuccess && pin.Value.Digest == current.Digest ? pin.Value.Manifest.Plan : null;
        var node = DynamicExecution.Node(plan, scope.StepKey);
        if (plan is null || node is null || node.Type is not ("parallel" or "join" or "map" or "approval"))
            throw new DynamicExecutionRejectedException("control_pin_denied");
        var existing = await DynamicStepRows.ReadAsync(c, tx, scope, node.Id, ct);
        if (existing?.Result is { }) return new(plan, node, existing.Input, existing);
        if (current.Cursor != node.Id) throw new DynamicExecutionRejectedException("control_cursor_denied");
        var input = await DynamicStepRows.ResolveInputAsync(c, tx, scope, request.Start, node.InputFrom, ct)
            ?? throw new DynamicExecutionRejectedException("control_input_denied");
        return new(plan, node, input, existing);
    }
}
