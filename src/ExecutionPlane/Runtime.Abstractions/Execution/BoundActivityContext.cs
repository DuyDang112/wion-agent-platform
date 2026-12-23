namespace WionAgent.Runtime.Abstractions;

/// <summary>
/// Identifies one successfully bound activity attempt. Authority is checked against its live database lease.
/// </summary>
public sealed class BoundActivityContext
{
    internal BoundActivityContext(
        ActivityBinding binding,
        Guid fence,
        string manifestDigest,
        string? traceParent,
        bool requiresPureTaskGrant,
        bool requiresStepReleasePolicyLock)
    {
        Binding = binding;
        Fence = fence;
        ManifestDigest = manifestDigest;
        TraceParent = traceParent;
        RequiresPureTaskGrant = requiresPureTaskGrant;
        RequiresStepReleasePolicyLock = requiresStepReleasePolicyLock;
    }

    public ExecutionScope Scope => Binding.Scope;

    public string ManifestDigest
    {
        get;
    }

    public string? TraceParent
    {
        get;
    }

    internal ActivityBinding Binding
    {
        get;
    }

    internal Guid Fence
    {
        get;
    }

    internal bool RequiresPureTaskGrant
    {
        get;
    }

    internal bool RequiresStepReleasePolicyLock
    {
        get;
    }
}
