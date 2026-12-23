namespace WionAgent.ControlPlane.Resources.Infrastructure;

public sealed record SetMcpConnection(
    Guid ServerId,
    string AuthMode,
    string? ClientId,
    string? Secret,
    bool Enabled,
    long ExpectedRevision,
    DateTimeOffset? ExpiresAt = null)
{
    public override string ToString() => $"MCP connection {ServerId} [redacted]";
}

public sealed record RegisterMcpTool(
    Guid Id,
    Guid ConnectionId,
    string Name,
    int Version,
    string RemoteName,
    string Description,
    string InputSchema,
    string OutputSchema,
    string AuthMode = "bearer");

public sealed record SyncMcpTool(
    Guid Id,
    string Name,
    int Version,
    string RemoteName,
    long ExpectedConnectionRevision,
    bool ConfirmReadOnly,
    string? ExpectedInputSchema = null,
    string? ExpectedOutputSchema = null);

public sealed record BeginMcpOAuth(
    Guid ConnectionId,
    long ExpectedRevision,
    string ClientId,
    string? ClientSecret = null)
{
    public override string ToString() => $"Begin OAuth {ConnectionId} [redacted]";
}

public sealed record CompleteMcpOAuth(
    string State,
    string Code)
{
    public override string ToString() => "Complete MCP OAuth [redacted]";
}
