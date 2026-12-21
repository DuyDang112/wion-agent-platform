using WionAgent.Workflow.Definitions;

namespace WionAgent.Business.Sdk;

/// <summary>Builds the same authoring document as YAML and UI JSON. Compilation is a separate concern.</summary>
public sealed class WorkflowBuilder(string name, int version, string schema, string entrypoint)
{
    private readonly List<NodeDefinition> _nodes = [];
    private int _maxCalls = 1;
    private decimal _maxCost = 1m;

    public WorkflowBuilder Budget(int maxCalls, decimal maxCost)
    {
        _maxCalls = maxCalls;
        _maxCost = maxCost;
        return this;
    }

    public WorkflowBuilder Activity(string id, string uses, string input, string next) =>
        Add(new() { Id = id, Type = "activity", Uses = uses, InputFrom = input, Next = next });

    public WorkflowBuilder Task(string id, string uses, string input, string next, string? approval = null) =>
        Add(new() { Id = id, Type = "task", Uses = uses, InputFrom = input, Next = next, MutationApproval = approval });

    public WorkflowBuilder Agent(string id, string uses, string input, string next) =>
        Add(new() { Id = id, Type = "agent", Uses = uses, InputFrom = input, Next = next });

    public WorkflowBuilder AgentWithConversation(string id, string uses, string input, string next) =>
        Add(new() { Id = id, Type = "agent", Uses = uses, InputFrom = input, Next = next, ConversationMemory = true });

    public WorkflowBuilder AgentWithMemory(string id, string uses, string input, string next, params string[] memoryFrom) =>
        Add(new() { Id = id, Type = "agent", Uses = uses, InputFrom = input, Next = next, MemoryFrom = memoryFrom });

    public WorkflowBuilder Tool(string id, string uses, string input, string next) =>
        Add(new() { Id = id, Type = "tool", Uses = uses, InputFrom = input, Next = next });
 
    public WorkflowBuilder MutationTool(string id, string uses, string input, string next, string approval) =>
        Add(new() { Id = id, Type = "tool", Uses = uses, InputFrom = input, Next = next, MutationApproval = approval }); 

    public WorkflowBuilder Switch(string id, string input, string field,
        string @default, params BranchDefinition[] cases) =>
        Add(new() { Id = id, Type = "switch", InputFrom = input, Field = field, Default = @default, Cases = cases });

    public WorkflowBuilder Parallel(string id, string input, string join, params string[] branches) =>
        Add(new() { Id = id, Type = "parallel", InputFrom = input, Next = join, Branches = branches });

    public WorkflowBuilder Join(string id, string input, string next, string schema, params FieldMapping[] mappings) =>
        Add(new() { Id = id, Type = "join", InputFrom = input, Next = next, OutputSchema = schema, Mappings = mappings });

    public WorkflowBuilder Map(string id, string input, string next, string schema, params FieldMapping[] mappings) =>
        Add(new() { Id = id, Type = "map", InputFrom = input, Next = next, OutputSchema = schema, Mappings = mappings });

    public WorkflowBuilder Approval(string id, string input, int timeoutSeconds, string approve, string reject, string timeout) =>
        Add(new()
        {
            Id = id, Type = "approval", InputFrom = input, ApprovalTimeoutSeconds = timeoutSeconds, Default = timeout,
            Cases = [new() { Value = "approve", Target = approve }, new() { Value = "reject", Target = reject }]
        });

    public WorkflowBuilder End(string id, string input, string outcome) =>
        Add(new() { Id = id, Type = "end", InputFrom = input, Outcome = outcome });

    public WorkflowBuilder Add(NodeDefinition node)
    {
        _nodes.Add(node);
        return this;
    }

    public WorkflowDefinition Build() => new()
    {
        Name = name,
        Version = version,
        InputSchema = schema,
        Entrypoint = entrypoint,
        MaxModelCalls = _maxCalls,
        MaxCostUsd = _maxCost,
        Nodes = _nodes.ToArray()
    };
}
