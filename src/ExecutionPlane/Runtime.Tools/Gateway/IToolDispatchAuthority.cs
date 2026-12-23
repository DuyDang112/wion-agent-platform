using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Tools;

internal interface IToolDispatchAuthority
{
    bool IsBoundTo(
        ExecutionScope scope,
        string activityType);

    Task<bool> CanSendAsync(
        ToolInvocation invocation,
        ToolDispatch dispatch,
        CancellationToken ct);
}
