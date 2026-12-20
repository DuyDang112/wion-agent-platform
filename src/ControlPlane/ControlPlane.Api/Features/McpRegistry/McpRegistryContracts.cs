namespace WionAgent.ControlPlane.Api;

public sealed record RegisterMcpServer(Guid Id, string Name, string Kind, string Endpoint,
    string? TokenEndpoint = null, string? Audience = null, string? Scopes = null,
    string? AuthorizationEndpoint = null, string? RedirectUri = null);
public sealed record SetMcpConnection(Guid ServerId, string AuthMode, string? ClientId, string? Secret,
    bool Enabled, long ExpectedRevision, DateTimeOffset? ExpiresAt = null)
{
    public override string ToString() => $"MCP connection {ServerId}; secret=[redacted]";
}
public sealed record RegisterMcpTool(Guid Id, Guid ConnectionId, string Name, int Version, string RemoteName,
    string Description, string InputSchema, string OutputSchema, string AuthMode = "bearer");
public sealed record SetMcpPermission(bool Enabled, long ExpectedRevision);
public sealed record McpServerInfo(Guid Id, string Name, string Kind, string Endpoint, string TokenEndpoint, string Audience, string Scopes);
public sealed record McpConnectionInfo(Guid Id, Guid ServerId, string Mode, bool Enabled, long Revision, DateTimeOffset? ExpiresAt);
public sealed record McpToolInfo(Guid Id, Guid ConnectionId, Guid CapabilityVersionId, string Reference, string RemoteName,
    string Description, string InputSchema, string OutputSchema, bool Enabled, long Revision);
