using System.Globalization;
using System.Text.Json.Serialization;

namespace WionAgent.Workflow.Definitions;

/// <summary>Operator-approved connection semantics. Credential material is held separately.</summary>
public sealed record HttpConnectionDefinition
{
    public const string Version1 = "wionagent.io/connection/v1";
    public string ApiVersion { get; init; } = "";
    public string Name { get; init; } = "";
    public int Version { get; init; }
    public string Kind { get; init; } = "";
    public string Origin { get; init; } = "";
    public HttpConnectionAuthentication Authentication { get; init; } = new();
    public HttpOperationDefinition[] Operations { get; init; } = [];

    [JsonIgnore]
    public string Reference => $"{Name}@{Version.ToString(CultureInfo.InvariantCulture)}";
}

public sealed record HttpConnectionAuthentication
{
    public string Type { get; init; } = "";
    public string? CredentialRef { get; init; }
    public string? Audience { get; init; }
    public string[]? Scopes { get; init; }
}

/// <summary>An immutable operation uses flat parameter and body contracts and a literal relative path.</summary>
public sealed record HttpOperationDefinition
{
    public string Name { get; init; } = "";
    public int Version { get; init; }
    public string Method { get; init; } = "";
    public string PathTemplate { get; init; } = "";
    public string[] RequiredPathParameters { get; init; } = [];
    public string[] QueryParameters { get; init; } = [];
    public string? BodySchema { get; init; }
    public string InputSchema { get; init; } = "";
    public string OutputSchema { get; init; } = "";
    public bool? ReadOnly { get; init; }
    public int TimeoutSeconds { get; init; }
    public string? IdempotencyProfile { get; init; }

    [JsonIgnore]
    public string Reference => $"{Name}@{Version.ToString(CultureInfo.InvariantCulture)}";
}

public sealed record BoundHttpOperation(Guid ConnectionVersionId, string ConnectionRef, HttpOperationDefinition Operation)
{
    public (Guid Id, string Digest) Pin()
    {
        var raw = DefinitionContent.Encode(this);
        return (DefinitionContent.Id(raw), DefinitionContent.Digest(raw));
    }
}
