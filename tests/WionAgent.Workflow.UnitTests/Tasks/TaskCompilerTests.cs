using System.Text.Json;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Compiler;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Serialization;
using WionAgent.Workflow.UnitTests.Fixtures;
using Xunit;

namespace WionAgent.Workflow.UnitTests.Tasks;

public sealed class TaskCompilerTests
{
    private const string Input = """{"type":"object","required":["orderId"],"properties":{"orderId":{"type":"string"}},"additionalProperties":false}""";
    private const string Output = """{"type":"object","required":["decision"],"properties":{"decision":{"type":"string","enum":["eligible","ineligible"]}},"additionalProperties":false}""";

    [Theory]
    [InlineData("refund-dynamic", "dag-v1.plan.json")]
    [InlineData("refund-parallel-approval", "dag-v2.plan.json")]
    public void CompilingLegacyWorkflowsPreservesCanonicalBytes(string name, string fixture)
    {
        var plan = new WorkflowCompiler().Compile(DefinitionsFixture.Read(name), DefinitionsFixture.Capabilities());
        Assert.Equal(File.ReadAllText(Baseline(fixture)), DefinitionContent.Encode(plan));
    }

    [Fact]
    public void ReadingLegacyManifestPreservesCanonicalBytes()
    {
        var raw = File.ReadAllText(Baseline("dag-v2.manifest.json"));
        Assert.Equal(raw, DefinitionContent.Encode(JsonSerializer.Deserialize<PublishedExecutionManifest>(raw)));
    }

    [Fact]
    public void RuleYamlAndJsonUseTheSameTypedLiteralsAndLowerToActivity()
    {
        var fromYaml = YamlDefinitionReader.ReadTask(RuleYaml);
        var fromJson = JsonSerializer.Deserialize<TaskDefinition>(JsonSerializer.Serialize(fromYaml))!;
        var capability = TaskCompiler.Normalize(fromYaml);
        Assert.Equal(DefinitionContent.Pin(capability), DefinitionContent.Pin(TaskCompiler.Normalize(fromJson)));
        var plan = new WorkflowCompiler().Compile(Workflow(capability), [capability]);
        Assert.Equal(WorkflowCompiler.TaskVersion, plan.CompilerVersion);
        var task = Assert.Single(plan.Nodes, n => n.Id == "step");
        Assert.Equal("activity", task.Type);
        Assert.Equal(TaskKind.Rule, task.TaskKind);
        Assert.Equal(DefinitionContent.Pin(capability).Id, task.CapabilityVersionId);
    }

    [Fact]
    public void TaskAliasRequiresExactSupportedCapability()
    {
        var capability = TaskCompiler.Normalize(YamlDefinitionReader.ReadTask(RuleYaml));
        var workflow = Workflow(capability);
        var compiler = new WorkflowCompiler();
        Assert.Throws<DefinitionException>(() => compiler.Compile(workflow, []));
        Assert.Throws<DefinitionException>(() => compiler.Compile(workflow with
        {
            Nodes = [workflow.Nodes[0] with { Uses = "orders.check@latest" }, workflow.Nodes[1]]
        }, [capability]));
        Assert.Throws<DefinitionException>(() => compiler.Compile(workflow with
        {
            Nodes = [workflow.Nodes[0] with { Type = "activity" }, workflow.Nodes[1]]
        }, [capability]));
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
        var plan = new WorkflowCompiler().Compile(Workflow(mcp), [mcp]);
        var task = Assert.Single(plan.Nodes, n => n.TaskKind is not null);
        Assert.Equal(TaskKind.Mcp, task.TaskKind);
        Assert.Equal("tool", task.Type);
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
                PathParameters = new() { ["orderId"] = "orderId" }
            }
        };
        var descriptor = TaskCompiler.Normalize(document, connection);
        Assert.Equal(connection.Pin().Id, descriptor.TaskSpec!.Http!.OperationVersionId);
        Assert.Equal(connection.Pin().Digest, descriptor.TaskSpec.Http.OperationDigest);
        Assert.False(descriptor.ReadOnly);
        var unapproved = Workflow(descriptor);
        var compiler = new WorkflowCompiler();
        Assert.Throws<DefinitionException>(() => compiler.Compile(unapproved, [descriptor]));
        Assert.Throws<DefinitionException>(() => TaskCompiler.Normalize(
            document with { Spec = document.Spec with { OperationRef = "orders.record@2" } }, connection));
        Assert.Throws<DefinitionException>(() => TaskCompiler.Normalize(
            document with { AgentExposure = new() { Enabled = true } }, connection));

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
            Name = "orders.seed", Kind = "activity", HandlerKey = "orders.seed.v1",
            InputSchema = Input, OutputSchema = Input
        };
        var plan = compiler.Compile(gated with
        {
            Entrypoint = "seed",
            Nodes = [new() { Id = "seed", Type = "activity", Uses = seed.Reference, Next = "review" },
                .. gated.Nodes.Select(node => node.Id is "review" or "step" ? node with { InputFrom = "seed" } : node)]
        }, [seed, descriptor]);
        var tool = Assert.Single(plan.Nodes, n => n.TaskKind == TaskKind.Http);
        Assert.Equal("review", tool.MutationApproval);
        Assert.Equal("tool", tool.Type);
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
        Assert.Throws<DefinitionException>(() => TaskCompiler.Normalize(task));
    }

    [Theory]
    [InlineData("version: 1", "version: 1\nversion: 2")]
    [InlineData("kind: rule", "kind: &task rule")]
    [InlineData("kind: rule", "kind: rule\nendpoint: https://example.invalid")]
    public void RejectsDuplicateKeysAliasesAndUnknownYamlFields(string from, string to) =>
        Assert.ThrowsAny<Exception>(() => YamlDefinitionReader.ReadTask(RuleYaml.Replace(from, to, StringComparison.Ordinal)));

    private static string Baseline(string filename) => Path.Combine(AppContext.BaseDirectory, "Baseline", filename);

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
