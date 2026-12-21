using System.Text.Json;

namespace WionAgent.Workflow.Definitions;

/// <summary>Explicit fail-closed JSON Schema subset: flat closed objects, required primitive properties and string enums.
/// No coercion, external refs, regex, arbitrary expressions or unsupported keywords.</summary>
public static class BoundedObjectSchema
{
    public static bool IsSupported(string schema) => TryParse(schema, out _);

    public static bool Validate(string json, string schema)
    {
        if (!TryParse(schema, out var rules)) return false;
        try
        {
            using var doc = Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;
            foreach (var property in root.EnumerateObject())
            {
                if (!rules!.Properties.TryGetValue(property.Name, out var rule) ||
                    !Matches(property.Value, rule)) return false;
            }
            return rules!.Required.All(name => root.TryGetProperty(name, out _));
        }
        catch (JsonException) { return false; }
        catch (ArgumentException) { return false; }
    }

    public static bool CanBind(string sourceSchema, string targetSchema)
    {
        if (!TryParse(sourceSchema, out var source) || !TryParse(targetSchema, out var target))
            return false;
        foreach (var (name, rule) in source!.Properties)
        {
            if (!target!.Properties.TryGetValue(name, out var expected) || rule.Type != expected.Type)
                return false;
            if (expected.Values is not null &&
                (rule.Values is null || rule.Values.Any(x => !expected.Values.Contains(x))))
                return false;
        }
        return target!.Required.All(source.Required.Contains);
    }

    public static bool CanMapField(string sourceSchema, string field, string targetSchema, string target)
    {
        if (!TryParse(sourceSchema, out var source) || !TryParse(targetSchema, out var destination) ||
            !source!.Required.Contains(field) || !source.Properties.TryGetValue(field, out var from) ||
            !destination!.Properties.TryGetValue(target, out var to) || from.Type != to.Type)
            return false;
        return to.Values is null || from.Values is not null && from.Values.All(to.Values.Contains);
    }

    public static bool CoversRequired(string schema, IEnumerable<string> fields) =>
        TryParse(schema, out var rules) && rules!.Required.All(fields.ToHashSet(StringComparer.Ordinal).Contains);

    public static bool HasRequiredString(string schema, string field) =>
        TryParse(schema, out var rules) && rules!.Required.Contains(field) &&
        rules.Properties.TryGetValue(field, out var rule) && rule.Type == "string";

    public static string? FieldType(string schema, string field, bool required) =>
        TryParse(schema, out var rules) && (!required || rules!.Required.Contains(field)) &&
        rules!.Properties.TryGetValue(field, out var property) ? property.Type : null;

    public static bool AcceptsLiteral(string schema, string field, JsonElement literal) =>
        literal.ValueKind != JsonValueKind.Undefined && literal.GetRawText().Length <= 16_384 &&
        TryParse(schema, out var rules) && rules!.Properties.TryGetValue(field, out var property) &&
        Matches(literal, property);

    private static bool TryParse(string schema, out Rules? rules)
    {
        rules = null;
        try
        {
            using var doc = Parse(schema);
            var root = doc.RootElement;
            if (!Only(root, "type", "required", "properties", "additionalProperties") ||
                ReadString(root, "type") != "object" ||
                !root.TryGetProperty("additionalProperties", out var extras) ||
                extras.ValueKind != JsonValueKind.False ||
                !root.TryGetProperty("properties", out var properties) ||
                properties.ValueKind != JsonValueKind.Object) return false;

            var result = new Dictionary<string, Rule>(StringComparer.Ordinal);
            foreach (var property in properties.EnumerateObject())
            {
                if (result.Count >= 32 || property.Name.Length is < 1 or > 64 ||
                    !Only(property.Value, "type", "enum")) return false;
                var type = ReadString(property.Value, "type");
                if (type is not ("string" or "boolean" or "integer" or "number")) return false;
                HashSet<string>? values = null;
                if (property.Value.TryGetProperty("enum", out var e))
                {
                    if (type != "string" || !ReadStrings(e, out values)) return false;
                }
                result.Add(property.Name, new(type, values));
            }
            var required = new HashSet<string>(StringComparer.Ordinal);
            if (root.TryGetProperty("required", out var r) &&
                (!ReadStrings(r, out required) || required.Any(x => !result.ContainsKey(x)))) return false;
            rules = new(result, required);
            return true;
        }
        catch (JsonException) { return false; }
        catch (ArgumentException) { return false; }
    }

    private static JsonDocument Parse(string json)
    {
        if (json is null || System.Text.Encoding.UTF8.GetByteCount(json) > 16_384)
            throw new JsonException();
        return JsonDocument.Parse(json, new JsonDocumentOptions
        {
            MaxDepth = 16,
            AllowDuplicateProperties = false
        });
    }

    private static bool Only(JsonElement root, params string[] names) =>
        root.ValueKind == JsonValueKind.Object &&
        root.EnumerateObject().All(x => names.Contains(x.Name, StringComparer.Ordinal));

    private static string? ReadString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var x) && x.ValueKind == JsonValueKind.String
            ? x.GetString() : null;

    private static bool ReadStrings(JsonElement array, out HashSet<string> values)
    {
        values = new(StringComparer.Ordinal);
        if (array.ValueKind != JsonValueKind.Array || array.GetArrayLength() > 32) return false;
        foreach (var x in array.EnumerateArray())
            if (x.ValueKind != JsonValueKind.String || x.GetString() is not { Length: > 0 and <= 128 } v || !values.Add(v)) return false;
        return true;
    }

    private static bool Matches(JsonElement value, Rule rule) => rule.Type switch
    {
        "string" => value.ValueKind == JsonValueKind.String &&
            (rule.Values is null || rule.Values.Contains(value.GetString()!)),
        "boolean" => value.ValueKind is JsonValueKind.True or JsonValueKind.False,
        "integer" => value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _),
        "number" => value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out _),
        _ => false
    };

    private static bool TryHasProperty(this JsonElement element, string name) =>
        element.TryGetProperty(name, out _);

    private sealed record Rule(string Type, HashSet<string>? Values);
    private sealed record Rules(Dictionary<string, Rule> Properties, HashSet<string> Required);
}
