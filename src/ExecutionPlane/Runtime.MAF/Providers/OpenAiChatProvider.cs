using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
namespace WionAgent.Runtime.MAF;

/// <summary>One bounded standard-tier text Chat Completions dispatch; no retries, tools or arbitrary endpoints.
/// The gateway owns reservation, receipt and settlement. A rejected candidate can still have known usage.</summary>
public sealed class OpenAiChatProvider(HttpClient http, OpenAiProviderOptions options, IRunJsonArtifacts artifacts,
    ILogger<OpenAiChatProvider> logger)
{
    public async Task<Result<ModelResult>> SendWithKeyAsync(ModelRequest request, string? apiKey, CancellationToken ct, string? pinnedModel = null)
    {
        if (!options.Enabled || string.IsNullOrWhiteSpace(apiKey)
            || request.MaxOutputTokens != DefaultExecutionProfile.RealOutputTokens)
            return RuntimeErrors.Fail<ModelResult>("openai_configuration_denied", ErrorKind.Forbidden);
        var modelName = pinnedModel ?? DefaultExecutionProfile.RealModelName;
        var wire = await artifacts.ReadAsync(request.Scope, request.Input, ct);
        if (!wire.IsSuccess) return Result<ModelResult>.Failure(wire.Error!);
        var decoded = ChatPayloadCodec.Decode(wire.Value);
        if (!decoded.IsSuccess) return Result<ModelResult>.Failure(decoded.Error!);
        var p = decoded.Value;
        using var message = new HttpRequestMessage(HttpMethod.Post, "https://api.openai.com/v1/chat/completions");
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
        message.Headers.TryAddWithoutValidation("X-Client-Request-Id", request.CallId.ToString("N"));
        var body = new Dictionary<string, object>
        {
            ["model"] = modelName,
            ["messages"] = new[] { new { role = "system", content = p.System }, new { role = "user", content = p.User } },
            ["max_completion_tokens"] = request.MaxOutputTokens,
            ["n"] = 1,
            ["stream"] = false,
            ["store"] = false,
            ["service_tier"] = "default",
            ["response_format"] = new { type = "json_object" }
        };
        if (modelName == DefaultExecutionProfile.RealModelName) body["reasoning_effort"] = "none";
        message.Content = JsonContent.Create(body);
        // No retry policy. A single local dispatch is not an exactly-once provider guarantee.
        using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode) return RuntimeErrors.Fail<ModelResult>("openai_outcome_unknown", ErrorKind.UnknownOutcome);
        string? requestId = response.Headers.TryGetValues("x-request-id", out var ids) ? ids.FirstOrDefault() : null;
        if (requestId?.Length > 200) requestId = null;
        var raw = await ReadBoundedAsync(response.Content, ct);
        if (raw is null) return RuntimeErrors.Fail<ModelResult>("openai_response_bound", ErrorKind.UnknownOutcome);
        try
        {
            using var doc = JsonDocument.Parse(raw, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 32 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return RuntimeErrors.Fail<ModelResult>("openai_protocol_unknown", ErrorKind.UnknownOutcome);
            var model = String(root, "model"); var tier = String(root, "service_tier");
            var pricingKnown = model == modelName && tier == "default";
            var usage = ReadUsage(root, pricingKnown);
            var missing = new ArtifactReference(Guid.Empty, "", "application/json", 0);
            var candidate = new ModelResult(missing, requestId, usage);
            // An unexpected route/tier may carry charges outside our price card; do not release hold or output.
            if (!pricingKnown) return Result<ModelResult>.Success(candidate);
            if (!root.TryGetProperty("choices", out var choices) || choices.ValueKind != JsonValueKind.Array || choices.GetArrayLength() != 1)
                return Result<ModelResult>.Success(candidate);
            var choice = choices[0];
            if (String(choice, "finish_reason") != "stop" || !choice.TryGetProperty("message", out var assistant)
                || String(assistant, "role") != "assistant" || String(assistant, "refusal") is { Length: > 0 }
                || assistant.TryGetProperty("tool_calls", out var calls) && calls.ValueKind != JsonValueKind.Null
                || String(assistant, "content") is not { } output || !JsonPayload.IsValid(output))
                return Result<ModelResult>.Success(candidate);
            if (ct.IsCancellationRequested) return Result<ModelResult>.Success(candidate);
            // Preserve known usage even when candidate persistence fails or cancellation wins.
            try
            {
                using var persist = new CancellationTokenSource(TimeSpan.FromSeconds(3));
                var saved = await artifacts.SaveAsync(request.Scope, ExecutionIdentity.ModelOutput(request.Scope, request.Slot), output, persist.Token);
                return Result<ModelResult>.Success(saved.IsSuccess ? candidate with { Output = saved.Value } : candidate);
            }
            catch (Exception ex)
            {
                logger.LogWarning("Provider result storage failed: {Type}", ex.GetType().Name);
                return Result<ModelResult>.Success(candidate);
            }
        }
        catch (JsonException) { return RuntimeErrors.Fail<ModelResult>("openai_protocol_unknown", ErrorKind.UnknownOutcome); }
        catch (InvalidOperationException) { return RuntimeErrors.Fail<ModelResult>("openai_protocol_unknown", ErrorKind.UnknownOutcome); }
    }
    private static string? String(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var x) && x.ValueKind == JsonValueKind.String ? x.GetString() : null;
    private static long? Number(JsonElement e, string key) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var x) && x.ValueKind == JsonValueKind.Number && x.TryGetInt64(out var n) && n >= 0 ? n : null;
    private static UsageMeasurement ReadUsage(JsonElement root, bool routeKnown)
    {
        if (!root.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object) return new(null, null, null, false, null);
        var input = Number(u, "prompt_tokens"); var output = Number(u, "completion_tokens");
        long? cached = null;
        bool unsupported = false;
        if (u.TryGetProperty("prompt_tokens_details", out var pd) && pd.ValueKind == JsonValueKind.Object)
        {
            cached = Number(pd, "cached_tokens"); unsupported = Number(pd, "audio_tokens") > 0;
        }
        if (u.TryGetProperty("completion_tokens_details", out var cd) && cd.ValueKind == JsonValueKind.Object)
            unsupported |= Number(cd, "audio_tokens") > 0;
        bool complete = routeKnown && !unsupported && input is >= 0 and <= int.MaxValue && output is >= 0 and <= int.MaxValue
            && cached is >= 0 && cached <= input && Number(u, "total_tokens") == input + output;
        return new(input, output, cached, complete, null);
    }
    private static async Task<byte[]?> ReadBoundedAsync(HttpContent content, CancellationToken ct)
    {
        const int limit = 64 * 1024;
        if (content.Headers.ContentLength > limit) return null;
        await using var stream = await content.ReadAsStreamAsync(ct);
        var bytes = new byte[limit + 1];
        var count = await stream.ReadAtLeastAsync(bytes, bytes.Length, throwOnEndOfStream: false, ct);
        return count > limit ? null : bytes[..count];
    }
}
public sealed record OpenAiProviderOptions(bool Enabled);
