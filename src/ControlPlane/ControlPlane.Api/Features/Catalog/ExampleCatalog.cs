using WionAgent.Workflow.Serialization;

namespace WionAgent.ControlPlane.Api;

/// <summary>Trusted, embedded synthetic examples. No client-supplied file paths.</summary>
internal sealed class ExampleCatalog
{
    private readonly Dictionary<string, AuthoringRequest> _examples = new(StringComparer.Ordinal);
    public ExampleCatalog()
    {
        var assembly = typeof(ExampleCatalog).Assembly;
        string Read(string resource)
        {
            using var stream = assembly.GetManifestResourceStream(resource) ?? throw new InvalidOperationException("Example resource missing: " + resource);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
        void Add(string workflow, params string[] agents) => _examples.Add(workflow, new AuthoringRequest
        {
            Workflow = YamlDefinitionReader.ReadWorkflow(Read("workflows/" + workflow + ".yaml")),
            Agents = agents.Select(a => YamlDefinitionReader.ReadCapability(Read("agents/" + a + ".yaml"))).ToArray()
        });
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
    internal string[] Names => _examples.Keys.Order(StringComparer.Ordinal).ToArray();
    internal AuthoringRequest? Get(string name) => _examples.GetValueOrDefault(name);
}
