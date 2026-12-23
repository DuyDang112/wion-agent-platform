using System.Data.Common;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Tools;

internal sealed class ToolInvoker(
    IServiceProvider services,
    IToolDispatchAuthority authority,
    IRunJsonArtifacts artifacts,
    IToolCallStore calls) : IToolInvoker
{
    public Task<Result<ToolResult>> InvokeTaskAsync(
        PreparedTask task,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var request = task.Request;
        var capability = task.Pin.Capability;
        if (!authority.IsBoundTo(request.Scope, DynamicExecution.TaskActivity) ||
            task.Pin.Kind is not (TaskKind.Http or TaskKind.Mcp or TaskKind.RegisteredTool) ||
            capability.HandlerKey is not { } handler)
        {
            return Task.FromResult(Denied());
        }

        var invocation = new ToolInvocation(
            request.Scope,
            request.TaskVersionId,
            handler,
            request.Input,
            task.InputJson,
            Task: task);
        return InvokeAsync(invocation, ct);
    }

    public async Task<Result<ToolResult>> InvokeFunctionAsync(
        AgentRequest agent,
        PinnedAgentFunction function,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!agent.SideEffectsDisabled || !authority.IsBoundTo(agent.Scope, DynamicExecution.AgentActivity))
        {
            return Denied();
        }

        var input = await artifacts.ReadAsync(agent.Scope, agent.Input, ct);
        if (!input.IsSuccess)
        {
            return Result<ToolResult>.Failure(input.Error!);
        }

        var invocation = new ToolInvocation(
            agent.Scope,
            function.VersionId,
            function.Handler,
            agent.Input,
            input.Value,
            Function: function);
        return await InvokeAsync(invocation, ct);
    }

    private async Task<Result<ToolResult>> InvokeAsync(
        ToolInvocation invocation,
        CancellationToken ct)
    {
        if (services.GetKeyedService<IToolAdapter>(McpToolBinding.DispatchKey(invocation.Handler)) is not { } adapter)
        {
            return invocation.Function is null
                ? RuntimeErrors.Fail<ToolResult>("tool_handler_not_registered")
                : RuntimeErrors.Fail<ToolResult>("maf_function_unavailable", ErrorKind.Unavailable);
        }

        var prepared = await adapter.PrepareAsync(invocation, ct);
        if (!prepared.IsSuccess)
        {
            return Result<ToolResult>.Failure(prepared.Error!);
        }

        var dispatch = prepared.Value;
        var enabled = dispatch.Enabled && MutationDispatchPolicy.HostAllows(invocation.Mutation);
        var claim = await calls.ClaimAsync(invocation, dispatch, enabled, ct);
        if (!claim.IsSuccess)
        {
            return Result<ToolResult>.Failure(claim.Error!);
        }

        if (!claim.Value.MayDispatch)
        {
            return claim.Value.Output is { } output ? Confirmed(output) : Unknown();
        }

        return await DispatchAsync(invocation, dispatch, ct);
    }

    private async Task<Result<ToolResult>> DispatchAsync(
        ToolInvocation invocation,
        ToolDispatch dispatch,
        CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(dispatch.TimeoutSeconds));
            var json = await dispatch.SendAsync(ActionKey(invocation.Scope), AuthorizeAsync, timeout.Token);
            var confirmed = await calls.ConfirmAsync(invocation, dispatch, json, timeout.Token);
            if (confirmed.IsSuccess)
            {
                return Confirmed(confirmed.Value);
            }
        }
        catch (Exception error) when (error is HttpRequestException or OperationCanceledException or
            InvalidDataException or JsonException or InvalidOperationException or KeyNotFoundException or
            DbException or DecoderFallbackException)
        {
            // Any interruption after the permit commits leaves an unresolved outcome.
        }

        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            await calls.MarkUnknownAsync(invocation.Scope, cleanup.Token);
        }
        catch (Exception error) when (error is DbException or OperationCanceledException)
        {
            // A dispatching receipt also requires reconciliation.
        }

        ct.ThrowIfCancellationRequested();
        return Unknown();

        async Task<bool> AuthorizeAsync(CancellationToken token) =>
            MutationDispatchPolicy.HostAllows(invocation.Mutation) && await authority.CanSendAsync(invocation, dispatch, token);
    }

    private static string ActionKey(ExecutionScope scope) =>
        $"wion:{scope.Project.OrganizationId:N}:{scope.Project.ProjectId:N}:{scope.RunId:N}:{scope.InvocationId:N}";

    private static Result<ToolResult> Denied() =>
        RuntimeErrors.Fail<ToolResult>("tool_dispatch_denied", ErrorKind.Forbidden);

    private static Result<ToolResult> Confirmed(ArtifactReference output) =>
        Result<ToolResult>.Success(new(output, ActionState.Confirmed, null, null));

    private static Result<ToolResult> Unknown() =>
        Result<ToolResult>.Success(new(null, ActionState.Unknown, null, "tool_outcome_unknown"));
}
