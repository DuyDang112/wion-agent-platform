using System.Text.Json;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Planning;
using WionAgent.Workflow.Planning.Workflows;
using WionAgent.Workflow.Planning.Tasks;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Serialization;
using WionAgent.Workflow.UnitTests.Fixtures;
using Xunit;

namespace WionAgent.Workflow.UnitTests.Tasks;

public sealed class TaskDefinitionCompilerTests
{
    private const string Input = """{"type":"object","required":["orderId"],"properties":{"orderId":{"type":"string"}},"additionalProperties":false}""";
    private const string Output = """{"type":"object","required":["decision"],"properties":{"decision":{"type":"string","enum":["eligible","ineligible"]}},"additionalProperties":false}""";

    [Theory]
    [InlineData("refund-dynamic", TaskKind.Custom)]
    [InlineData("order-http-lookup", TaskKind.RegisteredTool)]
    public void RegisteredHandlersUseTheSameTaskActivityAndQueue(string name, TaskKind expectedKind)
    {
        var plan = new WorkflowPlanCompiler().Compile(DefinitionsFixture.Read(name), DefinitionsFixture.Capabilities());
        var node = Assert.Single(plan.Nodes, item => item.Type == "task");
        Assert.Equal(expectedKind, node.TaskKind);
        Assert.Equal((DynamicExecution.TaskActivity, "task", ExecutionTopology.TaskQueue),
            DynamicExecution.Route(node.Type));
        Assert.Equal("task", DynamicExecution.Route("approval").Pool);
        Assert.NotEqual(DynamicExecution.Route("approval").Queue, DynamicExecution.Route(node.Type).Queue);
    }

    [Fact]
    public void RuleYamlAndJsonUseTheSameTypedLiteralsAndTaskKind()
    {
        var fromYaml = YamlDefinitionReader.ReadTask(RuleYaml);
        var fromJson = JsonSerializer.Deserialize<TaskDefinition>(JsonSerializer.Serialize(fromYaml))!;
        var capability = TaskDefinitionCompiler.Normalize(fromYaml);
        Assert.Equal(DefinitionContent.Pin(capability), DefinitionContent.Pin(TaskDefinitionCompiler.Normalize(fromJson)));
        var plan = new WorkflowPlanCompiler().Compile(Workflow(capability), [capability]);
        Assert.Equal(CompiledWorkflowPlan.CurrentVersion, plan.CompilerVersion);
        var task = Assert.Single(plan.Nodes, n => n.Id == "step");
        Assert.Equal("task", task.Type);
        Assert.Equal(TaskKind.Rule, task.TaskKind);
        Assert.Equal(DefinitionContent.Pin(capability).Id, task.CapabilityVersionId);
    }

    [Theory]
    [InlineData("activity")]
    [InlineData("tool")]
    public void WorkflowRequiresTaskNodesWithExactSupportedCapability(string oldNodeType)
    {
        var capability = TaskDefinitionCompiler.Normalize(YamlDefinitionReader.ReadTask(RuleYaml));
        var workflow = Workflow(capability);
        var compiler = new WorkflowPlanCompiler();
        Assert.Throws<DefinitionException>(() => compiler.Compile(workflow, []));
        Assert.Throws<DefinitionException>(() => compiler.Compile(workflow with
        {
            Nodes = [workflow.Nodes[0] with { Uses = "orders.check@latest" }, workflow.Nodes[1]]
        }, [capability]));
        Assert.Throws<DefinitionException>(() => compiler.Compile(workflow with
        {
            Nodes = [workflow.Nodes[0] with { Type = oldNodeType }, workflow.Nodes[1]]
        }, [capability]));
        Assert.Throws<ArgumentException>(() => DynamicExecution.Route(oldNodeType));
    }

    [Fact]
    public void RegisteredMcpAliasReusesTheExistingCapabilityIdentity()
    {
        var mcp = new CapabilityDefinition
        {
            Name = "orders.mcp",
            Kind = "tool",
            HandlerKey = "mcp.registry." + Guid.NewGuid().ToString("N"),
            Mcp = new(Guid.NewGuid(), "bearer"),
            InputSchema = Input,
            OutputSchema = Output
        };
        var plan = new WorkflowPlanCompiler().Compile(Workflow(mcp), [mcp]);
        var task = Assert.Single(plan.Nodes, n => n.TaskKind is not null);
        Assert.Equal(TaskKind.Mcp, task.TaskKind);
        Assert.Equal("task", task.Type);
        Assert.Equal(DefinitionContent.Pin(mcp).Id, task.CapabilityVersionId);
        Assert.Equal(DefinitionContent.Pin(mcp).Digest, task.CapabilityDigest);
    }

    [Fact]
    public void HttpTaskPinsApprovedOperationAndMutationUsesTheExistingApprovalValidation()
    {
        var connection = new BoundHttpOperation(Guid.NewGuid(), "erp@1", new()
        {
            Name = "orders.record",
            Version = 1,
            Method = "POST",
            PathTemplate = "/orders/{orderId}",
            RequiredPathParameters = ["orderId"],
            InputSchema = Input,
            OutputSchema = Output,
            TimeoutSeconds = 10,
            ReadOnly = false,
            IdempotencyProfile = "action-key-v1"
        });
        var document = new TaskDefinition
        {
            ApiVersion = TaskDefinition.Version1,
            Kind = "http",
            Name = "orders.record",
            Version = 2,
            InputSchema = Input,
            OutputSchema = Output,
            Spec = new()
            {
                ConnectionRef = "erp@1",
                OperationRef = "orders.record@1",
                PathParameters = new()
                {
                    ["orderId"] = "orderId"
                }
            }
        };
        var descriptor = TaskDefinitionCompiler.Normalize(document, connection);
        Assert.Equal(connection.Pin().Id, descriptor.TaskSpec!.Http!.OperationVersionId);
        Assert.Equal(connection.Pin().Digest, descriptor.TaskSpec.Http.OperationDigest);
        Assert.False(descriptor.ReadOnly);
        var unapproved = Workflow(descriptor);
        var compiler = new WorkflowPlanCompiler();
        Assert.Throws<DefinitionException>(() => compiler.Compile(unapproved, [descriptor]));
        Assert.Throws<DefinitionException>(() => TaskDefinitionCompiler.Normalize(
            document with
            {
                Spec = document.Spec with
                {
                    OperationRef = "orders.record@2"
                }
            }, connection));
        Assert.Throws<DefinitionException>(() => TaskDefinitionCompiler.Normalize(
            document with
            {
                AgentExposure = new()
                {
                    Enabled = true
                }
            }, connection));

        var gated = unapproved with
        {
            Entrypoint = "review",
            Nodes =
            [
                new() { Id = "review", Type = "approval", ApprovalTimeoutSeconds = 120, Default = "stopped",
                    Cases = [new() { Value = "approve", Target = "step" }, new() { Value = "reject", Target = "stopped" }] },
                new() { Id = "stopped", Type = "end", InputFrom = "seed", Outcome = "stopped" },
                unapproved.Nodes[0] with { MutationApproval = "review" },
                unapproved.Nodes[1]
            ]
        };
        // Every end requires a dominating artifact source, including the rejected branch.
        var seed = new CapabilityDefinition
        {
            Name = "orders.seed",
            Kind = "activity",
            HandlerKey = "orders.seed.v1",
            InputSchema = Input,
            OutputSchema = Input
        };
        var plan = compiler.Compile(gated with
        {
            Entrypoint = "seed",
            Nodes = [new() { Id = "seed", Type = "task", Uses = seed.Reference, Next = "review" },
                .. gated.Nodes.Select(node => node.Id is "review" or "step" ? node with { InputFrom = "seed" } : node)]
        }, [seed, descriptor]);
        var tool = Assert.Single(plan.Nodes, n => n.TaskKind == TaskKind.Http);
        Assert.Equal("review", tool.MutationApproval);
        Assert.Equal("task", tool.Type);
    }

    [Theory]
    [InlineData("operator: equals", "operator: greaterThan")]
    [InlineData("field: orderId", "field: missing")]
    [InlineData("decision: eligible", "decision: true")]
    [InlineData("kind: rule", "kind: custom")]
    [InlineData("spec:", "spec:\n  operationRef: orders.other@1")]
    public void RejectsInvalidTaskKindTypedLiteralsAndExtraneousPayload(string from, string to)
    {
        var task = YamlDefinitionReader.ReadTask(RuleYaml.Replace(from, to, StringComparison.Ordinal));
        Assert.Throws<DefinitionException>(() => TaskDefinitionCompiler.Normalize(task));
    }

    [Theory]
    [InlineData("version: 1", "version: 1\nversion: 2")]
    [InlineData("kind: rule", "kind: &task rule")]
    [InlineData("kind: rule", "kind: rule\nendpoint: https://example.invalid")]
    public void RejectsDuplicateKeysAliasesAndUnknownYamlFields(string from, string to) =>
        Assert.ThrowsAny<Exception>(() => YamlDefinitionReader.ReadTask(RuleYaml.Replace(from, to, StringComparison.Ordinal)));

    private static WorkflowDefinition Workflow(CapabilityDefinition capability) => new()
    {
        Name = "task-demo",
        Entrypoint = "step",
        InputSchema = capability.InputSchema,
        MaxModelCalls = 0,
        MaxCostUsd = 0,
        Nodes =
        [
            new() { Id = "step", Type = "task", Uses = capability.Reference, Next = "done" },
            new() { Id = "done", Type = "end", InputFrom = "step", Outcome = "completed" }
        ]
    };

    private static readonly string RuleYaml = $$"""
        apiVersion: wionagent.io/task/v1
        name: orders.check
        version: 1
        kind: rule
        inputSchema: '{{Input}}'
        outputSchema: '{{Output}}'
        spec:
          expression:
            all:
              - field: orderId
                operator: equals
                value: ORD-1
          onTrue:
            decision: eligible
          onFalse:
            decision: ineligible
        agentExposure:
          enabled: false
        """;
}
