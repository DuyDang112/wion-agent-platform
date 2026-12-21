namespace WionAgent.Runtime.Infrastructure;

/// <summary>Serialized only inside the scoped credential vault.</summary>
public sealed record HttpTaskCredential(string Secret, string? ClientId)
{
    public override string ToString() => "HTTP connection credential";
}
