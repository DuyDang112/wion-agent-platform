using WionAgent.Runtime.Abstractions.Dynamic;
using Microsoft.Extensions.DependencyInjection;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.Execution.TaskWorker;

public sealed class ReadOnlyOrderTool(
    [FromKeyedServices("wionagent:tool")] IExecutionPolicy policy, IRunJsonArtifacts artifacts) : IToolInvoker
{
    public async Task<Result<ToolResult>> InvokeAsync(ToolRequest request, CancellationToken ct)
    {
        if (!request.SideEffectsDisabled || request.BusinessActionKey is not null)
            return RuntimeErrors.Fail<ToolResult>("tool_request_denied", ErrorKind.Forbidden);
        var allowed = await policy.CheckAsync(request.Scope, request.ToolVersionId, false, ct);
        if (!allowed.IsSuccess) return Result<ToolResult>.Failure(allowed.Error!);
        var input = await artifacts.ReadAsync(request.Scope, request.Input, ct);
        if (!input.IsSuccess) return Result<ToolResult>.Failure(input.Error!);
        {
            using var doc = System.Text.Json.JsonDocument.Parse(input.Value);
            if (!doc.RootElement.TryGetProperty("orderId", out var order) ||
                order.ValueKind != System.Text.Json.JsonValueKind.String || order.GetString() != "ORD-1001")
                return RuntimeErrors.Fail<ToolResult>("order_not_found", ErrorKind.NotFound);
        }
        // No business writes or integration network here. Immutable fixture yields identical bytes on activity replay.
        var output = await artifacts.SaveAsync(request.Scope, ExecutionIdentity.StepOutput(request.Scope), DefaultExecutionProfile.OrderJson, ct);
        return output.IsSuccess ? Result<ToolResult>.Success(new(output.Value, ActionState.Confirmed, null, null))
            : Result<ToolResult>.Failure(output.Error!);
    }
}
