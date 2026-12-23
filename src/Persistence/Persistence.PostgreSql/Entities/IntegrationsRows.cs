namespace WionAgent.Persistence.PostgreSql.Entities;

public sealed class HttpConnectionVersionsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid VersionId
    {
        get; set;
    }
    public Guid ConnectionId
    {
        get; set;
    }
    public int Version
    {
        get; set;
    }
    public string Digest { get; set; } = null!;
    public string CanonicalJson { get; set; } = null!;
}

public sealed class HttpConnectionsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid Id
    {
        get; set;
    }
    public string Name { get; set; } = null!;
    public bool Enabled
    {
        get; set;
    }
    public long Revision
    {
        get; set;
    }
    public Guid? CredentialVersion
    {
        get; set;
    }
    public long? CredentialRevision
    {
        get; set;
    }
    public string? CredentialKey
    {
        get; set;
    }
    public byte[]? CredentialCipher
    {
        get; set;
    }
}

public sealed class HttpOperationVersionsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid VersionId
    {
        get; set;
    }
    public Guid ConnectionVersion
    {
        get; set;
    }
    public string Name { get; set; } = null!;
    public int Version
    {
        get; set;
    }
    public string Digest { get; set; } = null!;
    public string CanonicalJson { get; set; } = null!;
}

public sealed class McpConnectionsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid Id
    {
        get; set;
    }
    public Guid ServerId
    {
        get; set;
    }
    public string AuthMode { get; set; } = null!;
    public string ClientId { get; set; } = null!;
    public string KeyId { get; set; } = null!;
    public byte[]? Encrypted
    {
        get; set;
    }
    public DateTimeOffset? ExpiresAt
    {
        get; set;
    }
    public bool Enabled
    {
        get; set;
    }
    public long Revision
    {
        get; set;
    }
    public byte[]? OauthRefresh
    {
        get; set;
    }
    public long RefreshGeneration
    {
        get; set;
    }
    public bool RefreshClaimed
    {
        get; set;
    }
}

public sealed class McpOauthStatesRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public string StateHash { get; set; } = null!;
    public string Actor { get; set; } = null!;
    public Guid ConnectionId
    {
        get; set;
    }
    public long ExpectedRevision
    {
        get; set;
    }
    public string KeyId { get; set; } = null!;
    public byte[] Encrypted { get; set; } = null!;
    public DateTimeOffset ExpiresAt
    {
        get; set;
    }
}

public sealed class McpServersRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid Id
    {
        get; set;
    }
    public string Name { get; set; } = null!;
    public string Endpoint { get; set; } = null!;
    public string ServerKind { get; set; } = null!;
    public string TokenEndpoint { get; set; } = null!;
    public string Audience { get; set; } = null!;
    public string Scopes { get; set; } = null!;
    public string AuthorizationEndpoint { get; set; } = null!;
    public string RedirectUri { get; set; } = null!;
}

public sealed class McpToolsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid Id
    {
        get; set;
    }
    public Guid ConnectionId
    {
        get; set;
    }
    public Guid CapabilityVersion
    {
        get; set;
    }
    public string RemoteName { get; set; } = null!;
    public string Description { get; set; } = null!;
    public string CapabilityJson { get; set; } = null!;
    public string Digest { get; set; } = null!;
}

public sealed class OrganizationModelProvidersRow
{
    public Guid Org
    {
        get; set;
    }
    public string Provider { get; set; } = null!;
    public bool Enabled
    {
        get; set;
    }
    public long Revision
    {
        get; set;
    }
    public string KeyId { get; set; } = null!;
    public byte[]? Encrypted
    {
        get; set;
    }
    public DateTimeOffset UpdatedAt
    {
        get; set;
    }
}

internal sealed class ProviderCredentialsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public string Provider { get; set; } = null!;
    public long Revision
    {
        get; set;
    }
    public bool Enabled
    {
        get; set;
    }
    public string KeyId { get; set; } = null!;
    public byte[]? Encrypted
    {
        get; set;
    }
    public DateTimeOffset UpdatedAt
    {
        get; set;
    }
}

public sealed class TaskPermissionsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid CapabilityVersion
    {
        get; set;
    }
    public bool Enabled
    {
        get; set;
    }
    public long Revision
    {
        get; set;
    }
}

public sealed class TaskVersionsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid CapabilityVersion
    {
        get; set;
    }
    public Guid TaskId
    {
        get; set;
    }
    public long DraftRevision
    {
        get; set;
    }
    public string Kind { get; set; } = null!;
    public Guid? ConnectionVersion
    {
        get; set;
    }
    public Guid? OperationVersion
    {
        get; set;
    }
}

public sealed class ToolPermissionsRow
{
    public Guid Org
    {
        get; set;
    }
    public Guid Project
    {
        get; set;
    }
    public Guid ToolId
    {
        get; set;
    }
    public bool Enabled
    {
        get; set;
    }
    public long Revision
    {
        get; set;
    }
}
