using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.Workflow.Serialization;

namespace WionAgent.ControlPlane.Definitions.Infrastructure;

internal sealed class ExampleCatalog
{
    private readonly Dictionary<string, AuthoringRequest> examples = new(StringComparer.Ordinal);

    internal ExampleCatalog()
    {
        Add("refund-dynamic");
        Add("refund-dynamic-v2", "refund-reviewer");
        Add("refund-parallel", "refund-reviewer");
        Add("refund-parallel-approval", "refund-reviewer");
        Add("refund-multi-agent", "refund-reviewer");
        Add("order-http-lookup");
        Add("order-mcp-lookup");
        Add("order-approval-mutation");
        Add("order-agent-collaboration", "order-grounded-reviewer", "order-verifier");
        Add("order-agent-mcp-collaboration", "order-mcp-reviewer", "order-verifier");
        Add("order-agent-function", "order-grounded-reviewer");
        Add("order-agent-conversation", "order-conversation-reviewer");
    }

    internal string[] Names => examples.Keys.Order(StringComparer.Ordinal).ToArray();

    internal AuthoringRequest? Find(string name) => examples.GetValueOrDefault(name);

    private void Add(
        string workflow,
        params string[] agents)
    {
        examples.Add(workflow, new AuthoringRequest
        {
            Workflow = YamlDefinitionReader.ReadWorkflow(Read($"workflows/{workflow}.yaml")),
            Agents = agents.Select(agent => YamlDefinitionReader.ReadCapability(Read($"agents/{agent}.yaml")))
                .ToArray()
        });
    }

    private static string Read(string resource)
    {
        var assembly = typeof(ExampleCatalog).Assembly;
        using var stream = assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidOperationException($"Example resource missing: {resource}");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
