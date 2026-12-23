using System.Text;
using System.Text.Json;
using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Models;

namespace WionAgent.Runtime.MAF;

internal sealed class MafGuardrails(IJsonSchemaValidator validator)
{
    // Matches the current PostgresRunJsonArtifacts limit. Extract a shared
    // constant with the artifact owner after checking existing layout.
    private const int ArtifactMaxBytes = 16 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal Result<Unit> ValidateInputReference(ArtifactReference input) =>
        ValidateReference(input, Math.Min(ArtifactMaxBytes, RuntimeBounds.MaxJsonBytes),
            "agent_input_reference");

    internal Result<Unit> ValidateInput(ArtifactReference reference, string json, AgentExecutionSchemas schemas)
    {
        var shape = ValidateJson(reference, json, Math.Min(ArtifactMaxBytes, RuntimeBounds.MaxJsonBytes),
            objectOnly: false, "agent_input_invalid");
        if (!shape.IsSuccess)
            return shape;

        return ValidateSchema(json, schemas.Input, "agent_input_schema");
    }

    internal Result<Unit> ValidateContext(PinnedAgentExecution pin, AgentContextSnapshot snapshot)
    {
        if (pin.Profile is null)
            return snapshot.Items.Count == 0 ? Ok() : Reject("agent_context_profile_denied", ErrorKind.Forbidden);
        if (snapshot.Items.Count > 8 || snapshot.Items.Select(x => x.Id).Distinct(StringComparer.Ordinal).Count() != snapshot.Items.Count ||
            snapshot.Items.Count(x => x.Kind == "knowledge") != pin.Profile.Knowledge.Length ||
            snapshot.Items.Count(x => x.Kind == "memory") > 3 ||
            snapshot.Items.Count(x => x.Kind == "conversation-memory") > (pin.Profile.AllowConversationMemory ? 1 : 0) ||
            snapshot.Items.Count(x => x.Kind == "tool") > (pin.Function is null ? 0 : 1) ||
            StrictUtf8.GetByteCount(snapshot.Encode()) > 6_144)
            return Reject("agent_context_profile_denied", ErrorKind.Forbidden);
        foreach (var item in snapshot.Items)
        {
            if (!JsonPayload.Matches(item.Reference, item.Json)) return Reject("agent_context_integrity_denied", ErrorKind.Forbidden);
            var allowed = AgentContentPolicy.Screen(item.Json);
            if (!allowed.IsSuccess) return allowed;
        }
        return Ok();
    }

    internal Result<Unit> ValidatePrompt(ModelPrompt prompt)
    {
        // Cheap conservative text-size preflight. This is BYTES, not tokens,
        // and excludes JSON envelope/role escaping. The GatewayChatClient must
        // check exact serialized request size and the model's real token window.
        try
        {
            var bytes = (long)StrictUtf8.GetByteCount(prompt.System)
                + StrictUtf8.GetByteCount(prompt.User);
            return bytes <= RuntimeBounds.MaxJsonBytes
                ? Ok()
                : Reject("agent_prompt_out_of_bounds", ErrorKind.Validation);
        }
        catch (EncoderFallbackException)
        {
            return Reject("agent_prompt_encoding_invalid", ErrorKind.Validation);
        }
    }

    internal Result<Unit> ValidateOutputReference(ArtifactReference reference) =>
        ValidateReference(reference, ArtifactMaxBytes, "agent_output_reference");

    internal Result<Unit> ValidateOutput(ArtifactReference reference, string json, AgentExecutionSchemas schemas)
    {
        // Validate the EXACT JSON payload referenced by the returned artifact,
        // not a formatted/aggregated MAF response.Text.
        var shape = ValidateJson(reference, json, ArtifactMaxBytes, objectOnly: true, "agent_output_invalid");
        if (!shape.IsSuccess)
            return shape;

        var schema = ValidateSchema(json, schemas.Output, "agent_output_schema");
        if (!schema.IsSuccess)
            return schema;

        return Ok();
    }

    private Result<Unit> ValidateSchema(string json, string schema, string code)
    {
        var result = validator.Validate(json, schema);
        return !result.IsSuccess && result.Error!.Kind == ErrorKind.Validation
            ? Reject(code, ErrorKind.Validation) : result;
    }

    private static Result<Unit> ValidateReference(ArtifactReference reference, int limit, string code) =>
        reference.ArtifactId != Guid.Empty && reference.MediaType == "application/json"
        && !string.IsNullOrWhiteSpace(reference.Sha256) && reference.SizeBytes >= 1
        && reference.SizeBytes <= limit ? Ok() : Reject(code, ErrorKind.Validation);

    private static Result<Unit> ValidateJson(
        ArtifactReference reference, string json, int limit, bool objectOnly, string code)
    {
        var metadata = ValidateReference(reference, limit, code);
        if (!metadata.IsSuccess)
            return metadata;

        // Content digest/AEAD integrity and scope are guaranteed by the trusted
        // artifact reader; this also verifies actual UTF-8 size.
        try
        {
            if (StrictUtf8.GetByteCount(json) != reference.SizeBytes)
                return Reject(code, ErrorKind.Validation);
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                AllowDuplicateProperties = false,
                MaxDepth = 32
            });
            return !objectOnly || document.RootElement.ValueKind == JsonValueKind.Object
                ? Ok() : Reject(code, ErrorKind.Validation);
        }
        catch (JsonException)
        {
            return Reject(code, ErrorKind.Validation);
        }
        catch (EncoderFallbackException)
        {
            return Reject(code, ErrorKind.Validation);
        }
    }

    private static Result<Unit> Ok() => Result<Unit>.Success(default);
    private static Result<Unit> Reject(string code, ErrorKind kind) =>
        Result<Unit>.Failure(new(code, "Agent policy rejected this invocation content.", kind));
}
