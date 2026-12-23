using System.Text.Json;
using WionAgent.Runtime.Tools;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Bounded MCP 2025-06-18 Streamable HTTP with short-lived sessions.</summary>
public sealed class McpConnector(ConnectorTransport transport)
{
    public const string ProtocolVersion = "2025-06-18";

    public Task<string> CallAsync(Uri endpoint, string tool, string input, string key, CancellationToken ct,
        string? bearer = null, bool useLegacyToken = true, Func<CancellationToken, Task<bool>>? authorizeSend = null,
        McpDiscoveredTool? expectedTool = null) =>
        WithSessionAsync(endpoint, key, ct, bearer, useLegacyToken, async (session, token) =>
        {
            if (expectedTool is not null)
            {
                var available = await ListToolsAsync(endpoint, session, bearer!, token, authorizeSend);
                var live = available.SingleOrDefault(item => item.Name == tool);
                if (live?.OutputSchema is null || expectedTool.OutputSchema is null ||
                    !SameSchema(live.InputSchema, expectedTool.InputSchema) || !SameSchema(live.OutputSchema, expectedTool.OutputSchema))
                    throw new InvalidDataException("MCP tool schema changed.");
            }
            using var arguments = JsonDocument.Parse(input);
            await RequireSendAsync(authorizeSend, token);
            using var result = await RequestAsync(endpoint, session, key, expectedTool is null ? 2 : 12, "tools/call",
                new
                {
                    name = tool,
                    arguments = arguments.RootElement
                }, token, bearer, useLegacyToken);
            if (result.RootElement.TryGetProperty("isError", out var error) && error.ValueKind != JsonValueKind.False ||
                !result.RootElement.TryGetProperty("structuredContent", out var structured) || structured.ValueKind != JsonValueKind.Object)
                throw new InvalidDataException("MCP returned no successful structured output.");
            return structured.GetRawText();
        }, authorizeSend);

    public Task<IReadOnlyList<McpDiscoveredTool>> ListToolsAsync(Uri endpoint, string bearer, CancellationToken ct) =>
        WithSessionAsync(endpoint, Guid.NewGuid().ToString("N"), ct, bearer, false,
            (session, token) => ListToolsAsync(endpoint, session, bearer, token));

    private async Task<IReadOnlyList<McpDiscoveredTool>> ListToolsAsync(Uri endpoint, string? session,
        string bearer, CancellationToken ct, Func<CancellationToken, Task<bool>>? authorizeSend = null)
    {
        var tools = new Dictionary<string, McpDiscoveredTool>(StringComparer.Ordinal);
        string? cursor = null;
        for (var page = 0; page < 10; page++)
        {
            await RequireSendAsync(authorizeSend, ct);
            using var reply = await RequestAsync(endpoint, session, Guid.NewGuid().ToString("N"), page + 2, "tools/list",
                cursor is null ? new
                {
                } : new
                {
                    cursor
                }, ct, bearer, false);
            foreach (var item in reply.RootElement.GetProperty("tools").EnumerateArray())
            {
                var name = item.GetProperty("name").GetString();
                if (name is not { Length: >= 1 and <= 128 } || tools.Count == 100 ||
                    !tools.TryAdd(name, new(name, item.TryGetProperty("description", out var description) ? description.GetString() : null,
                        item.GetProperty("inputSchema").GetRawText(),
                        item.TryGetProperty("outputSchema", out var output) ? output.GetRawText() : null)))
                    throw new InvalidDataException("Invalid or oversized MCP tool list.");
            }
            if (!reply.RootElement.TryGetProperty("nextCursor", out var next))
                return tools.Values.ToArray();
            cursor = next.GetString();
            if (cursor is not { Length: >= 1 and <= 512 })
                throw new InvalidDataException("Invalid MCP cursor.");
        }
        throw new InvalidDataException("MCP page bound exceeded.");
    }

    private static bool SameSchema(string first, string second)
    {
        using var a = JsonDocument.Parse(first, new JsonDocumentOptions { AllowDuplicateProperties = false });
        using var b = JsonDocument.Parse(second, new JsonDocumentOptions { AllowDuplicateProperties = false });
        return JsonElement.DeepEquals(a.RootElement, b.RootElement);
    }

    private async Task<JsonDocument> RequestAsync(Uri endpoint, string? session, string key, int id,
        string method, object parameters, CancellationToken ct, string? bearer, bool useLegacyToken)
    {
        var payload = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id,
            method,
            @params = parameters
        });
        var reply = await transport.PostAsync(endpoint, payload, key, true, session, true, false, ct, bearer, useLegacyToken);
        return ParseResult(reply.Json, id);
    }

    private async Task<T> WithSessionAsync<T>(Uri endpoint, string key, CancellationToken ct, string? bearer,
        bool useLegacyToken, Func<string?, CancellationToken, Task<T>> operation,
        Func<CancellationToken, Task<bool>>? authorizeSend = null)
    {
        var initialize = JsonSerializer.Serialize(new
        {
            jsonrpc = "2.0",
            id = 1,
            method = "initialize",
            @params = new
            {
                protocolVersion = ProtocolVersion,
                capabilities = new
                {
                },
                clientInfo = new
                {
                    name = "WionAgent",
                    version = "1.6"
                }
            }
        });
        await RequireSendAsync(authorizeSend, ct);
        var handshake = await transport.PostAsync(endpoint, initialize, key + ":init", true, null, false, false, ct, bearer, useLegacyToken);
        try
        {
            using var initialized = ParseResult(handshake.Json, 1);
            if (initialized.RootElement.GetProperty("protocolVersion").GetString() != ProtocolVersion ||
                !initialized.RootElement.GetProperty("capabilities").TryGetProperty("tools", out _))
                throw new InvalidDataException("Unsupported MCP server.");
            await RequireSendAsync(authorizeSend, ct);
            await transport.PostAsync(endpoint, """{"jsonrpc":"2.0","method":"notifications/initialized"}""",
                key + ":ready", true, handshake.Session, true, true, ct, bearer, useLegacyToken);
            return await operation(handshake.Session, ct);
        }
        finally
        {
            if (handshake.Session is { } session)
            {
                using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                try
                {
                    if (authorizeSend is null || await authorizeSend(cleanup.Token))
                    {
                        await transport.CloseSessionAsync(endpoint, session, cleanup.Token, bearer, useLegacyToken);
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or
                    InvalidOperationException or Npgsql.NpgsqlException)
                {
                    // Session cleanup is best-effort and never replaces the tool response.
                }
            }
        }
    }

    private static Task RequireSendAsync(Func<CancellationToken, Task<bool>>? authorize, CancellationToken ct) =>
        authorize is null ? Task.CompletedTask : ToolDispatch.RequireSendAsync(authorize, ct);

    private static JsonDocument ParseResult(string json, int id)
    {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || root.GetProperty("jsonrpc").GetString() != "2.0" ||
            !root.GetProperty("id").TryGetInt32(out var actual) || actual != id ||
            root.TryGetProperty("error", out _) || !root.TryGetProperty("result", out var result) ||
            result.ValueKind != JsonValueKind.Object)
            throw new InvalidDataException("Invalid MCP JSON-RPC response.");
        return JsonDocument.Parse(result.GetRawText());
    }
}

public sealed record McpDiscoveredTool(string Name, string? Description, string InputSchema, string? OutputSchema);
