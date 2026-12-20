using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.Runtime.MAF;

/// <summary>Anthropic Messages and local OpenAI-compatible JSON-only text subset.
/// One dispatch; never retries. Provider identity and model are pinned by the gateway.</summary>
public sealed class AdditionalChatProvider(HttpClient http, IRunJsonArtifacts artifacts, ILogger<AdditionalChatProvider> logger)
{
    public static Uri? LocalEndpoint()
    {
        var raw = Environment.GetEnvironmentVariable("WION_LOCAL_LLM_ENDPOINT");
        return Uri.TryCreate(raw, UriKind.Absolute, out var uri) && uri.UserInfo.Length == 0 &&
            uri.Query.Length == 0 && uri.Fragment.Length == 0 && uri.AbsolutePath == "/v1/chat/completions" &&
            (uri.Scheme == "https" || uri.Scheme == "http" && uri.IsLoopback &&
                Environment.GetEnvironmentVariable("WION_ALLOW_LOCAL_HTTP") == "true" &&
                Environment.GetEnvironmentVariable("WION_PRODUCTION") != "true") ? uri : null;
    }

    public async Task<Result<ModelResult>> SendAsync(ModelRequest request, PinnedModelRoute route, string secret, CancellationToken ct)
    {
        var anthropic = route.Provider == "anthropic";
        var endpoint = anthropic ? new Uri("https://api.anthropic.com/v1/messages") :
            route.Provider == "local" ? LocalEndpoint() : null;
        if (endpoint is null || request.ModelVersionId != route.ModelVersionId ||
            request.MaxOutputTokens != route.MaxOutputTokens)
            return RuntimeErrors.Fail<ModelResult>("adapter_pin_denied", ErrorKind.Forbidden);
        var wire = await artifacts.ReadAsync(request.Scope, request.Input, ct);
        if (!wire.IsSuccess) return Result<ModelResult>.Failure(wire.Error!);
        var decoded = ChatPayloadCodec.Decode(wire.Value);
        if (!decoded.IsSuccess) return Result<ModelResult>.Failure(decoded.Error!);
        var payload = decoded.Value;
        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint);
        if (anthropic)
        {
            message.Headers.Add("x-api-key", secret);
            message.Headers.Add("anthropic-version", "2023-06-01");
            message.Content = JsonContent.Create(new
            {
                model = route.Model, system = payload.System, max_tokens = request.MaxOutputTokens,
                messages = new[] { new { role = "user", content = payload.User } }, stream = false
            });
        }
        else
        {
            message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", secret);
            message.Content = JsonContent.Create(new
            {
                model = route.Model, max_tokens = request.MaxOutputTokens, stream = false, n = 1,
                messages = new[] { new { role = "system", content = payload.System }, new { role = "user", content = payload.User } },
                response_format = new { type = "json_object" }
            });
        }
        using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode) return Unknown();
        const int limit = 64 * 1024;
        if (response.Content.Headers.ContentLength > limit) return Unknown();
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        var bytes = new byte[limit + 1];
        var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, false, ct);
        if (count > limit) return Unknown();
        try
        {
            using var document = JsonDocument.Parse(bytes.AsMemory(0, count), new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false });
            var root = document.RootElement;
            var usage = ReadUsage(root, anthropic, Text(root, "model") == route.Model);
            var id = response.Headers.TryGetValues(anthropic ? "request-id" : "x-request-id", out var ids) ? ids.FirstOrDefault() : null;
            var candidate = new ModelResult(new ArtifactReference(Guid.Empty, "", "application/json", 0),
                id is { Length: <= 200 } ? id : null, usage);
            var output = ReadOutput(root, anthropic);
            if (!usage.IsComplete || output is null || !JsonPayload.IsValid(output) || ct.IsCancellationRequested)
                return Result<ModelResult>.Success(candidate);
            try
            {
                using var persist = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                var saved = await artifacts.SaveAsync(request.Scope, ExecutionIdentity.ModelOutput(request.Scope, request.Slot), output, persist.Token);
                return Result<ModelResult>.Success(saved.IsSuccess ? candidate with { Output = saved.Value } : candidate);
            }
            catch (Exception ex)
            {
                logger.LogWarning("Model result storage failed: {Type}", ex.GetType().Name);
                return Result<ModelResult>.Success(candidate);
            }
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or KeyNotFoundException) { return Unknown(); }
    }

    private static Result<ModelResult> Unknown() => RuntimeErrors.Fail<ModelResult>("provider_outcome_unknown", ErrorKind.UnknownOutcome);
    private static JsonElement Field(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var result) ? result : default;
    private static string? Text(JsonElement element, string key) =>
        Field(element, key) is { ValueKind: JsonValueKind.String } field ? field.GetString() : null;
    private static long? Number(JsonElement element, string key) =>
        Field(element, key) is { ValueKind: JsonValueKind.Number } field && field.TryGetInt64(out var n) && n >= 0 ? n : null;

    private static UsageMeasurement ReadUsage(JsonElement root, bool anthropic, bool routeKnown)
    {
        var u = Field(root, "usage");
        var input = Number(u, anthropic ? "input_tokens" : "prompt_tokens");
        var output = Number(u, anthropic ? "output_tokens" : "completion_tokens");
        var details = Field(u, "prompt_tokens_details");
        var cached = anthropic ? Number(u, "cache_read_input_tokens") ?? 0 : Number(details, "cached_tokens") ?? 0;
        bool supported = anthropic
            ? (Number(u, "cache_creation_input_tokens") ?? 0) == 0 && cached == 0 &&
                Field(u, "server_tool_use").ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
            : Number(u, "total_tokens") == input + output && (Number(details, "audio_tokens") ?? 0) == 0 &&
                (Number(Field(u, "completion_tokens_details"), "audio_tokens") ?? 0) == 0;
        return new(input, output, cached, routeKnown && supported && input is >= 0 and <= int.MaxValue &&
            output is >= 0 and <= int.MaxValue && cached <= input, null);
    }

    private static string? ReadOutput(JsonElement root, bool anthropic)
    {
        var items = Field(root, anthropic ? "content" : "choices");
        if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() != 1) return null;
        var item = items[0];
        if (anthropic)
            return Text(root, "role") == "assistant" && Text(root, "stop_reason") == "end_turn" &&
                Text(item, "type") == "text" ? Text(item, "text") : null;
        var assistant = Field(item, "message");
        return Text(item, "finish_reason") == "stop" && Text(assistant, "role") == "assistant" &&
            Field(assistant, "tool_calls").ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
            ? Text(assistant, "content") : null;
    }
}
