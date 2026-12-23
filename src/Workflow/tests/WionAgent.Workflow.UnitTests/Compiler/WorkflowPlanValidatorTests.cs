using System.Text.Json;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Planning.Workflows;
using WionAgent.Workflow.UnitTests.Fixtures;
using Xunit;

namespace WionAgent.Workflow.UnitTests.Compiler;

public sealed class WorkflowPlanValidatorTests
{
    [Theory]
    [InlineData("order-agent-collaboration")]
    [InlineData("order-agent-conversation")]
    [InlineData("order-agent-function")]
    [InlineData("order-agent-mcp-collaboration")]
    [InlineData("order-approval-mutation")]
    [InlineData("order-http-lookup")]
    [InlineData("order-mcp-lookup")]
    [InlineData("refund-dynamic-v2")]
    [InlineData("refund-dynamic")]
    [InlineData("refund-multi-agent")]
    [InlineData("refund-parallel-approval")]
    [InlineData("refund-parallel")]
    public void CompilerProducesAValidPlanForEachExample(string name)
    {
        var definition = DefinitionsFixture.Read(name);
        var plan = new WorkflowPlanCompiler().Compile(definition, DefinitionsFixture.Capabilities());
        var restored = JsonSerializer.Deserialize<CompiledWorkflowPlan>(DefinitionContent.Encode(plan))!;

        Assert.Equal(CompiledWorkflowPlan.CurrentVersion, restored.CompilerVersion);
        Assert.True(WorkflowPlanValidator.IsValid(restored));
    }

    [Fact]
    public void ValidatorRejectsUnsupportedPlanVersion()
    {
        var definition = DefinitionsFixture.Read("refund-dynamic");
        var plan = new WorkflowPlanCompiler().Compile(definition, DefinitionsFixture.Capabilities()) with
        {
            CompilerVersion = "unsupported",
            WorkflowVersionId = Guid.Empty
        };
        plan = plan with
        {
            WorkflowVersionId = DefinitionContent.Id(DefinitionContent.Encode(plan))
        };

        Assert.False(WorkflowPlanValidator.IsValid(plan));
    }

    [Fact]
    public void ValidatorDeniesBrokenTaskAndFunctionPinsEvenWithMatchingContentIdentity()
    {
        var compiler = new WorkflowPlanCompiler();
        var capabilities = DefinitionsFixture.Capabilities();
        var taskPlan = compiler.Compile(DefinitionsFixture.Read("refund-dynamic"), capabilities);
        var functionPlan = compiler.Compile(DefinitionsFixture.Read("order-agent-collaboration"), capabilities);
        var task = Assert.Single(taskPlan.Nodes, node => node.Type == "task");
        var agent = Assert.Single(functionPlan.Nodes, node => node.FunctionVersionId.HasValue);

        AssertInvalid(taskPlan, task with
        {
            Type = "tool"
        });
        AssertInvalid(taskPlan, task with
        {
            TaskKind = (TaskKind)999
        });
        AssertInvalid(taskPlan, task with
        {
            CapabilityDigest = null
        });
        AssertInvalid(functionPlan, agent with
        {
            FunctionDigest = null
        });
    }

    private static void AssertInvalid(CompiledWorkflowPlan plan, CompiledNode malformed)
    {
        var altered = plan with
        {
            WorkflowVersionId = Guid.Empty,
            Nodes = plan.Nodes.Select(node => node.Id == malformed.Id ? malformed : node).ToArray()
        };
        altered = altered with
        {
            WorkflowVersionId = DefinitionContent.Id(DefinitionContent.Encode(altered))
        };

        Assert.False(WorkflowPlanValidator.IsValid(altered));
    }
}
