using WionAgent.Workflow.Planning;
using WionAgent.Workflow.Planning.Workflows;
using WionAgent.Workflow.UnitTests.Fixtures;
using Xunit;

namespace WionAgent.Workflow.UnitTests.Compiler;

public sealed class MutationGraphTests
{
    [Fact]
    public void BindsMutationToExclusiveApprovedEdge()
    {
        var plan = new WorkflowPlanCompiler().Compile(DefinitionsFixture.Read("order-approval-mutation"), DefinitionsFixture.Capabilities());
        Assert.Equal("gate", Assert.Single(plan.Nodes, n => n.Id == "record").MutationApproval);
    }

    [Theory]
    [InlineData("no-approval")]
    [InlineData("wrong-input")]
    [InlineData("reject-mutates")]
    [InlineData("timeout-mutates")]
    [InlineData("bypass")]
    [InlineData("readonly-binding")]
    public void RejectsUnsafeMutationGraph(string fault)
    {
        var graph = DefinitionsFixture.Read("order-approval-mutation");
        var broken = graph with
        {
            Nodes = graph.Nodes.Select(n => (n.Id, fault) switch
            {
                ("record", "no-approval") => n with { MutationApproval = null },
                ("record", "wrong-input") => n with { InputFrom = "lookup" },
                ("gate", "reject-mutates") => n with { Cases = n.Cases.Select(c => c.Value == "reject" ? c with { Target = "record" } : c).ToArray() },
                ("gate", "timeout-mutates") => n with { Default = "record" },
                ("lookup", "bypass") => n with { Next = "record" },
                ("lookup", "readonly-binding") => n with { MutationApproval = "gate" },
                _ => n
            }).ToArray()
        };
        Assert.Throws<DefinitionException>(() => new WorkflowPlanCompiler().Compile(broken, DefinitionsFixture.Capabilities()));
    }
}
