using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Tools;

internal sealed record ToolInvocation(
    ExecutionScope Scope,
    Guid Version,
    string Handler,
    ArtifactReference Input,
    string InputJson,
    PreparedTask? Task = null,
    PinnedAgentFunction? Function = null)
{
    internal bool Mutation => Task?.Pin.Capability.ReadOnly == false;

    public override string ToString() => "Pinned tool invocation";
}

internal sealed record HttpDispatchPin(
    HttpTaskSpec Operation,
    string Authentication,
    long Revision,
    string Fingerprint);

internal sealed record McpDispatchPin(
    Guid ToolId,
    McpToolBinding Binding,
    long Revision);

internal sealed record ToolDispatch(
    bool Enabled,
    int TimeoutSeconds,
    Func<string, Func<CancellationToken, Task<bool>>, CancellationToken, Task<string>> SendAsync,
    HttpDispatchPin? Http = null,
    McpDispatchPin? Mcp = null)
{
    internal string? Fingerprint => Http?.Fingerprint;

    internal static async Task RequireSendAsync(
        Func<CancellationToken, Task<bool>> authorize,
        CancellationToken ct)
    {
        if (!await authorize(ct))
        {
            throw new InvalidDataException("Connector access changed.");
        }
    }
}

internal interface IToolAdapter
{
    Task<Result<ToolDispatch>> PrepareAsync(
        ToolInvocation invocation,
        CancellationToken ct);
}
