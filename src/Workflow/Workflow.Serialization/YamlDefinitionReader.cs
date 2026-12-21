using WionAgent.Workflow.Definitions;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace WionAgent.Workflow.Serialization;

/// <summary>Strict, bounded YAML format. No anchors, aliases, tags, multiple documents or unknown keys.</summary>
public static class YamlDefinitionReader
{
    public static WorkflowDefinition ReadWorkflow(string yaml) => Read<WorkflowDefinition>(yaml);
    public static CapabilityDefinition ReadCapability(string yaml) => Read<CapabilityDefinition>(yaml);
    public static TaskDefinition ReadTask(string yaml)
    {
        var task = Read<TaskDefinition>(yaml, taskDocument: true);
        return task.ApiVersion == TaskDefinition.Version1 ? task : throw new InvalidDataException("Unsupported task API version.");
    }

    public static HttpConnectionDefinition ReadHttpConnection(string yaml)
    {
        var connection = Read<HttpConnectionDefinition>(yaml, taskDocument: true);
        return connection.ApiVersion == HttpConnectionDefinition.Version1 ? connection
            : throw new InvalidDataException("Unsupported connection API version.");
    }

    private static T Read<T>(string yaml, bool taskDocument = false)
    {
        var encoding = taskDocument ? new System.Text.UTF8Encoding(false, true) : System.Text.Encoding.UTF8;
        var size = encoding.GetByteCount(yaml);
        if (size < 1 || size > (taskDocument ? 16_384 : 65_536))
            throw new InvalidDataException("YAML size bound.");
        var parser = new Parser(new StringReader(yaml));
        int documents = 0, depth = 0, events = 0;
        while (parser.MoveNext())
        {
            if (++events > 8192) throw new InvalidDataException("YAML event bound.");
            if (parser.Current is AnchorAlias ||
                parser.Current is NodeEvent node && (!node.Anchor.IsEmpty || !node.Tag.IsEmpty))
                throw new InvalidDataException("YAML references and tags are disabled.");
            if (parser.Current is DocumentStart && ++documents > 1)
                throw new InvalidDataException("One YAML document required.");
            if (parser.Current is MappingStart or SequenceStart && ++depth > (taskDocument ? 24 : 16))
                throw new InvalidDataException("YAML depth bound.");
            if (parser.Current is MappingEnd or SequenceEnd) depth--;
        }
        var builder = new DeserializerBuilder()
            .WithNamingConvention(CamelCaseNamingConvention.Instance)
            .WithDuplicateKeyChecking();
        if (taskDocument) builder.WithTypeConverter(new TaskScalarYamlConverter());
        return builder.Build().Deserialize<T>(yaml) ?? throw new InvalidDataException("Empty YAML document.");
    }
}
