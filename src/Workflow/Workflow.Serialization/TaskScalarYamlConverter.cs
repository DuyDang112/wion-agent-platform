using System.Text.Json;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;

namespace WionAgent.Workflow.Serialization;

/// <summary>Task literals accept scalar strings and the JSON number, boolean and null spellings.</summary>
internal sealed class TaskScalarYamlConverter : IYamlTypeConverter
{
    public bool Accepts(Type type) => type == typeof(JsonElement);

    public object ReadYaml(IParser parser, Type type, ObjectDeserializer rootDeserializer)
    {
        var scalar = parser.Consume<Scalar>();
        var value = scalar.Value;
        if (scalar.Style == ScalarStyle.Plain && value.Length > 0 &&
            (char.IsAsciiDigit(value[0]) || value[0] == '-' || value is "true" or "false" or "null"))
        {
            try
            {
                using var document = JsonDocument.Parse(value);
                if (document.RootElement.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null)
                    return document.RootElement.Clone();
            }
            catch (JsonException)
            {
                // Plain YAML scalars that are not JSON literals are strings. The compiler checks the schema.
            }
        }
        return JsonSerializer.SerializeToElement(value);
    }

    public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer serializer) =>
        throw new NotSupportedException("Task YAML uses the declarative reader.");
}
