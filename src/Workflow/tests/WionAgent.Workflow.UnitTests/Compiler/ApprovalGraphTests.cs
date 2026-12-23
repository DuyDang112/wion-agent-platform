using WionAgent.Workflow.Planning;
using WionAgent.Workflow.Planning.Workflows;
using WionAgent.Workflow.UnitTests.Fixtures;
using Xunit;

namespace WionAgent.Workflow.UnitTests.Compiler;

public sealed class ApprovalGraphTests
{
    [Fact]
    public void CompilesBoundedApprovalWithThreeRoutes()
    {
        var plan = new WorkflowPlanCompiler().Compile(DefinitionsFixture.Read("refund-parallel-approval"), DefinitionsFixture.Capabilities());
        var gate = Assert.Single(plan.Nodes, n => n.Type == "approval");
        Assert.Equal(120, gate.ApprovalTimeoutSeconds);
        Assert.Equal("expired", gate.Default);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(86401)]
    public void RejectsUnboundedOrTooShortApproval(int seconds)
    {
        var definition = DefinitionsFixture.Read("refund-parallel-approval");
        var broken = definition with { Nodes = definition.Nodes.Select(n => n.Type == "approval" ? n with { ApprovalTimeoutSeconds = seconds } : n).ToArray() };
        Assert.Throws<DefinitionException>(() => new WorkflowPlanCompiler().Compile(broken, DefinitionsFixture.Capabilities()));
    }

    [Fact]
    public void RejectsMissingApprovalDecision()
    {
        var definition = DefinitionsFixture.Read("refund-parallel-approval");
        var broken = definition with { Nodes = definition.Nodes.Select(n => n.Type == "approval" ? n with { Cases = [n.Cases[0]] } : n).ToArray() };
        Assert.Throws<DefinitionException>(() => new WorkflowPlanCompiler().Compile(broken, DefinitionsFixture.Capabilities()));
    }
}
