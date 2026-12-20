namespace WionAgent.Workflow.Definitions;

/// <summary>Immutable tool definition references a project registry entry, never an endpoint or credential.</summary>
public sealed record McpToolBinding(Guid ConnectionId, string AuthMode)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool VerifyRemoteSchema { get; init; }

    public const string Handler = "mcp.registry";
    public static bool IsHandler(string? handler) =>
        handler is not null && handler.StartsWith(Handler + ".", StringComparison.Ordinal) &&
        Guid.TryParseExact(handler[(Handler.Length + 1)..], "N", out var id) && id != Guid.Empty;
    public static string DispatchKey(string handler) => IsHandler(handler) ? Handler : handler;
}
