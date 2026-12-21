using System.Text.Json;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure;

internal sealed record BoundHttpRequest(string Method, Uri Endpoint, string? Body, string Fingerprint)
{
    public override string ToString() => "Bound HTTP task request";
}

internal static class HttpTaskRequestBinder
{
    public static BoundHttpRequest? Bind(HttpConnectionDefinition connection, BoundHttpOperation operation,
        HttpTaskSpec spec, ArtifactReference reference, string input)
    {
        var pin = operation.Pin();
        if (pin != (spec.OperationVersionId, spec.OperationDigest) || operation.ConnectionVersionId != spec.ConnectionVersionId ||
            operation.ConnectionRef != connection.Reference || !JsonPayload.Matches(reference, input))
            return null;
        using var document = JsonDocument.Parse(input);
        var values = document.RootElement;
        if (values.ValueKind != JsonValueKind.Object) return null;
        var path = operation.Operation.PathTemplate;
        foreach (var parameter in spec.PathParameters)
        {
            var value = Scalar(values, parameter.Field);
            if (value is not { Length: >= 1 and <= 256 } || value is "." or ".." ||
                value.Any(c => char.IsControl(c) || c is '/' or '\\' or '%')) return null;
            path = path.Replace("{" + parameter.Target + "}", Uri.EscapeDataString(value), StringComparison.Ordinal);
        }
        if (path.Contains('{') || path.Contains('}')) return null;
        var query = new List<string>();
        foreach (var parameter in spec.QueryParameters)
        {
            var value = Scalar(values, parameter.Field);
            if (value is not { Length: <= 512 } || value.Any(char.IsControl)) return null;
            query.Add(Uri.EscapeDataString(parameter.Target) + "=" + Uri.EscapeDataString(value));
        }
        var url = connection.Origin + path + (query.Count == 0 ? "" : "?" + string.Join("&", query));
        if (url.Length > 4096 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.GetLeftPart(UriPartial.Authority) != connection.Origin || uri.Fragment.Length != 0 ||
            operation.Operation.BodySchema is null && spec.BodyFields.Length != 0) return null;
        string? body = null;
        if (operation.Operation.BodySchema is { } schema)
        {
            var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var field in spec.BodyFields)
                if (!values.TryGetProperty(field.Field, out var value) || !fields.TryAdd(field.Target, value)) return null;
            body = JsonSerializer.Serialize(fields);
            if (!JsonPayload.IsValid(body) || !BoundedObjectSchema.Validate(body, schema)) return null;
        }
        var fingerprint = DefinitionContent.Digest(DefinitionContent.Encode(new
        {
            spec.OperationVersionId, spec.OperationDigest, Method = operation.Operation.Method,
            Uri = uri.AbsoluteUri, Body = body, Input = reference
        }));
        return new(operation.Operation.Method, uri, body, fingerprint);
    }

    private static string? Scalar(JsonElement input, string field) =>
        input.TryGetProperty(field, out var value) ? value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.True or JsonValueKind.False or JsonValueKind.Number => value.GetRawText(),
            _ => null
        } : null;
}
