using System.Text.Json;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.Execution.Agent.Worker;

/// <summary>
/// Simulates a metered model dispatch with deterministic offline responses.
/// </summary>
public sealed class MockModelProvider(IRunJsonArtifacts artifacts)
{
    private const string AdviceJson =
        """{"decision":"eligible","reason":"Delivered order is marked refundable; human review is still required."}""";

    public async Task<Result<ModelResult>> SendAsync(ModelRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var fault = Environment.GetEnvironmentVariable("WION_MOCK_FAULT");
        if (fault == "delay" || fault == "second-delay" && request.Slot == 1) await Task.Delay(TimeSpan.FromSeconds(12), ct);
        if (fault == "unknown" || fault == "second-unknown" && request.Slot == 1)
            return RuntimeErrors.Fail<ModelResult>("mock_transport_unknown", ErrorKind.UnknownOutcome);

        var output = fault == "invalid-output" ? """{"decision":"unsupported","reason":"test"}""" : AdviceJson;
        if (fault != "invalid-output")
        {
            var wire = await artifacts.ReadAsync(request.Scope, request.Input, ct);
            if (!wire.IsSuccess) return Result<ModelResult>.Failure(wire.Error!);
            using var payload = JsonDocument.Parse(wire.Value);
            using var order = JsonDocument.Parse(payload.RootElement.GetProperty("User").GetString()!);
            if (order.RootElement.TryGetProperty("stage", out var stage))
                output = AdvancedOutput(order.RootElement, stage.GetString(), fault);
            else if (order.RootElement.TryGetProperty("refundable", out var flag) && flag.ValueKind == JsonValueKind.False)
                output = """{"decision":"ineligible","reason":"Order is not marked refundable."}""";
        }
        var usage = fault == "incomplete-usage" ? new UsageMeasurement(null, null, null, false, null)
            : new UsageMeasurement(120, 32, 0, true, null);
        var saved = await artifacts.SaveAsync(request.Scope, ExecutionIdentity.ModelOutput(request.Scope, request.Slot), output, ct);
        return saved.IsSuccess
            ? Result<ModelResult>.Success(new(saved.Value, "mock-" + request.CallId.ToString("N"), usage))
            : Result<ModelResult>.Failure(saved.Error!);
    }

    private static string AdvancedOutput(JsonElement request, string? stage, string? fault)
    {
        if (stage == "select-tool")
            return fault == "unexpected-tool" ? """{"tool":"record_review"}""" : AgentFunctionIntent.Json;
        var evidence = request.GetProperty("evidence").EnumerateArray().ToArray();
        var knowledge = evidence.FirstOrDefault(x => x.GetProperty("Kind").GetString() == "knowledge");
        var citation = knowledge.ValueKind == JsonValueKind.Object ? knowledge.GetProperty("Id").GetString() : "";
        if (fault == "invalid-citation") citation = "fabricated@1";
        var memory = evidence.Any(x => x.GetProperty("Kind").GetString() is "memory" or "conversation-memory");
        var tool = evidence.FirstOrDefault(x => x.GetProperty("Kind").GetString() == "tool");
        var eligible = tool.ValueKind == JsonValueKind.Object &&
            tool.GetProperty("Data").TryGetProperty("refundable", out var flag) && flag.ValueKind == JsonValueKind.True;
        return JsonSerializer.Serialize(new
        {
            decision = eligible ? "eligible" : "review",
            reason = memory ? "Prior accepted agent output is available; human review required." :
                eligible ? "Read-only lookup and curated policy available; human review required." : "Human review required.",
            citation
        });
    }
}
