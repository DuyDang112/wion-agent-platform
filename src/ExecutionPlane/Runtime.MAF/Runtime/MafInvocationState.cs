using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.MAF;

/// <summary>One invocation only. Never registered in DI, shared with another run,
/// put into session state, persisted, or exposed to a model/tool.</summary>
internal sealed class MafInvocationState(
    AgentRequest request,
    PinnedAgentExecution pin,
    MafPrompt prompt)
{
    private int _runStarted;
    private int _contextStarted;
    private int _forwarded;
    private AgentContextSnapshot? _context;
    internal AgentContextSnapshot Context => Volatile.Read(ref _context) ?? throw Reject("maf_context_not_validated", ErrorKind.Forbidden);
    private ArtifactReference? _accepted;
    private Error? _rejection;

    internal AgentRequest Request { get; } = request;
    internal PinnedAgentExecution Pin { get; } = pin;
    internal MafPrompt Prompt { get; } = prompt;

    // Conservative: this means the gateway adapter may have started, not that
    // the provider received a request or that billing actually occurred.
    internal bool GatewayMayHaveStarted => Volatile.Read(ref _forwarded) != 0;

    internal void BeginRun()
    {
        EnsureNotRejected();
        if (Interlocked.CompareExchange(ref _runStarted, 1, 0) != 0)
            throw Reject("maf_multiple_runs_denied", ErrorKind.Forbidden);
    }

    internal void BeginContext()
    {
        EnsureNotRejected();
        if (Volatile.Read(ref _runStarted) == 0
            || Interlocked.CompareExchange(ref _contextStarted, 1, 0) != 0)
            throw Reject("maf_context_lifecycle_denied", ErrorKind.Forbidden);
    }

    internal void CompleteContext(AgentContextSnapshot snapshot)
    {
        EnsureNotRejected();
        if (Volatile.Read(ref _contextStarted) == 0 ||
            Interlocked.CompareExchange(ref _context, snapshot, null) is not null)
            throw Reject("maf_context_lifecycle_denied", ErrorKind.Forbidden);
    }

    internal void CompleteFunction(AgentContextSnapshot snapshot)
    {
        EnsureNotRejected();
        if (Pin.Function is null || Volatile.Read(ref _forwarded) != 1 ||
            snapshot.Items.Count != Context.Items.Count + 1 ||
            snapshot.Items.Last().Kind != "tool" ||
            !snapshot.Items.Take(Context.Items.Count).SequenceEqual(Context.Items))
            throw Reject("maf_function_context_denied", ErrorKind.Forbidden);
        Volatile.Write(ref _context, snapshot);
    }

    internal void BeginGatewayCall(int slot)
    {
        EnsureNotRejected();
        _ = Context;
        if (slot < 0 || slot > (Pin.Function is null ? 0 : 1) ||
            Interlocked.CompareExchange(ref _forwarded, slot + 1, slot) != slot)
            throw Reject("maf_multiple_inference_denied", ErrorKind.Forbidden);
    }

    internal void Accept(ArtifactReference output)
    {
        EnsureNotRejected();
        if (Volatile.Read(ref _forwarded) != (Pin.Function is null ? 1 : 2) || Volatile.Read(ref _context) is null
            || Interlocked.CompareExchange(ref _accepted, output, null) is not null)
            throw Reject("maf_output_lifecycle_denied", ErrorKind.Forbidden);
    }

    // The invoker requires explicit acceptance from the native middleware and
    // checks that the adapter still points to the very same artifact.
    internal AgentResult GetAcceptedResult(ArtifactReference? currentOutput)
    {
        EnsureNotRejected();
        var accepted = Volatile.Read(ref _accepted);
        var context = Volatile.Read(ref _context);
        if (accepted is null || context is null || accepted != currentOutput)
            throw Reject("maf_accepted_output_missing", ErrorKind.UnknownOutcome);

        return new AgentResult(accepted, new[] { Request.Input }.Concat(context.Items.Select(x => x.Reference)).Distinct().ToArray(), "completed");
    }

    // Native middleware/provider signatures cannot return Result<T>. Bridge
    // only expected domain failures here; keep the first rejection sticky
    // even if a framework layer catches/turns it into a normal response.
    internal T Require<T>(Result<T> result) =>
        result.IsSuccess ? result.Value : throw Reject(result.Error!);

    internal MafCallRejectedException Reject(Error error)
    {
        RememberRejection(error);
        return new MafCallRejectedException(error);
    }

    internal void RememberRejection(Error error) =>
        Interlocked.CompareExchange(ref _rejection, error, null);

    internal MafCallRejectedException Reject(string code, ErrorKind kind) =>
        Reject(new Error(code, "The MAF invocation was rejected by its execution profile.", kind));

    internal void EnsureNotRejected()
    {
        if (Volatile.Read(ref _rejection) is { } rejected)
            throw new MafCallRejectedException(rejected);
    }
}
