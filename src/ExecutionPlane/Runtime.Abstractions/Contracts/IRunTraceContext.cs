namespace WionAgent.Runtime.Abstractions;

/// <summary>Optional correlation metadata from the authenticated run; never authority.</summary>
public interface IRunTraceContext
{
    string? TraceParent { get; }
}
