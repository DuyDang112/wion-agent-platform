using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Infrastructure;

public sealed class ConnectorTransport(HttpClient http, HttpClient? guarded = null, HttpClient? declarative = null) : IDisposable
{
    public void Dispose()
    {
        http.Dispose();
        guarded?.Dispose();
        declarative?.Dispose();
    }

    private HttpClient Client(bool useLegacyToken) => useLegacyToken ? http : guarded ?? http;

    internal async Task<string> SendTaskAsync(BoundHttpRequest call, string actionKey, string? bearer, CancellationToken ct)
    {
        var client = declarative ?? throw new InvalidOperationException("HTTP task transport unavailable.");
        using var request = new HttpRequestMessage(new HttpMethod(call.Method), call.Endpoint);
        if (call.Body is { } body) request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Add("Idempotency-Key", actionKey);
        if (bearer is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        var type = response.Content.Headers.ContentType;
        if (!response.IsSuccessStatusCode || type?.MediaType != "application/json" ||
            type.CharSet is { } charset && !charset.Equals("utf-8", StringComparison.OrdinalIgnoreCase) ||
            response.Content.Headers.ContentLength > 16_384)
            throw new InvalidDataException("Unsupported HTTP task response.");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var raw = await ReadJsonAsync(stream, ct);
        return JsonPayload.IsValid(raw) ? raw : throw new InvalidDataException("Invalid HTTP task response JSON.");
    }

    internal async Task CloseSessionAsync(Uri endpoint, string session, CancellationToken ct, string? bearer = null, bool useLegacyToken = true)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, endpoint);
        request.Headers.Add("Mcp-Session-Id", session);
        request.Headers.Add("MCP-Protocol-Version", McpConnector.ProtocolVersion);
        if ((bearer ?? (useLegacyToken ? Environment.GetEnvironmentVariable("WION_CONNECTOR_TOKEN") : null)) is { Length: > 0 } token)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await Client(useLegacyToken).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        // Some servers do not support DELETE. Do not retry cleanup or invalidate a confirmed read.
    }

    internal async Task<(string Json, string? Session)> PostAsync(Uri endpoint, string json, string actionKey,
        bool mcp, string? session, bool initialized, bool notification, CancellationToken ct, string? bearer = null, bool useLegacyToken = true)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (mcp) request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/event-stream"));
        request.Headers.Add("Idempotency-Key", actionKey);
        if (initialized) request.Headers.Add("MCP-Protocol-Version", McpConnector.ProtocolVersion);
        if (session is not null) request.Headers.Add("Mcp-Session-Id", session);
        if ((bearer ?? (useLegacyToken ? Environment.GetEnvironmentVariable("WION_CONNECTOR_TOKEN") : null)) is { Length: > 0 } token)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await Client(useLegacyToken).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (notification && response.StatusCode is HttpStatusCode.Accepted or HttpStatusCode.NoContent)
            return ("{}", null);
        var mediaType = response.Content.Headers.ContentType?.MediaType;
        if (!response.IsSuccessStatusCode || mediaType != "application/json" && !(mcp && mediaType == "text/event-stream"))
            throw new InvalidDataException("Unsupported connector HTTP response.");
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var raw = mediaType == "text/event-stream" ? await ReadEventAsync(stream, ct) : await ReadJsonAsync(stream, ct);
        if (!JsonPayload.IsValid(raw)) throw new InvalidDataException("Invalid connector JSON.");
        string? returnedSession = null;
        if (response.Headers.TryGetValues("Mcp-Session-Id", out var values))
        {
            returnedSession = values.SingleOrDefault();
            if (returnedSession is not { Length: >= 1 and <= 256 } || returnedSession.Any(c => c < 0x21 || c > 0x7e))
                throw new InvalidDataException("Invalid MCP session ID.");
        }
        return (raw, returnedSession);
    }

    private static async Task<string> ReadJsonAsync(Stream stream, CancellationToken ct)
    {
        var bytes = new byte[16_385];
        var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, ct);
        if (count is < 1 or > 16_384) throw new InvalidDataException("Connector response bound exceeded.");
        return new UTF8Encoding(false, true).GetString(bytes, 0, count);
    }

    private static async Task<string> ReadEventAsync(Stream stream, CancellationToken ct)
    {
        var bytes = new byte[16_384];
        var data = new StringBuilder();
        var end = 0;
        var lineStart = 0;
        var utf8 = new UTF8Encoding(false, true);
        while (end < bytes.Length)
        {
            var read = await stream.ReadAsync(bytes.AsMemory(end), ct);
            if (read == 0) break;
            var next = end + read;
            for (; end < next; end++)
            {
                if (bytes[end] != (byte)'\n') continue;
                var line = utf8.GetString(bytes, lineStart, end - lineStart).TrimEnd('\r');
                lineStart = end + 1;
                if (line.StartsWith("data:", StringComparison.Ordinal)) data.AppendLine(line[5..].TrimStart(' '));
                if (line.Length != 0 || data.Length == 0) continue;
                var json = data.ToString();
                using var message = JsonDocument.Parse(json);
                if (message.RootElement.ValueKind == JsonValueKind.Object && message.RootElement.TryGetProperty("id", out _) &&
                    !message.RootElement.TryGetProperty("method", out _)) return json;
                data.Clear();
            }
        }
        throw new InvalidDataException("MCP response stream ended or exceeded its bound.");
    }
}
