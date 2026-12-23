using WionAgent.Workflow.Planning;
using WionAgent.Workflow.Planning.Workflows;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.UnitTests.Fixtures;
using Xunit;

namespace WionAgent.Workflow.UnitTests.Compiler;

public sealed class ParallelGraphTests
{
    [Fact]
    public void ExtendedPlanIsStableAcrossNodeMemberAndMappingOrder()
    {
        var definition = DefinitionsFixture.Read("refund-parallel");
        var compiler = new WorkflowPlanCompiler();
        var capabilities = DefinitionsFixture.Capabilities();
        var reordered = definition with
        {
            Nodes = definition.Nodes.Reverse().Select(n => n with
            {
                Branches = n.Branches?.Reverse().ToArray(),
                Mappings = n.Mappings?.Reverse().ToArray()
            }).ToArray()
        };
        var plan = compiler.Compile(definition, capabilities);
        Assert.Equal(CompiledWorkflowPlan.CurrentVersion, plan.CompilerVersion);
        Assert.Equal(DefinitionContent.Encode(plan), DefinitionContent.Encode(compiler.Compile(reordered, capabilities)));
    }

    [Theory]
    [InlineData("order")]
    [InlineData("join")]
    [InlineData("input")]
    public void ValidatorRejectsChangedParallelPinsEvenWithMatchingContentIdentity(string fault)
    {
        var plan = new WorkflowPlanCompiler().Compile(DefinitionsFixture.Read("refund-parallel"), DefinitionsFixture.Capabilities());
        var nodes = plan.Nodes.Select(node => (fault, node.Id) switch
        {
            ("order", "fan-out") => node with { Branches = ["reviewer", "advisor"] },
            ("join", "fan-out") => node with { Next = "project-result" },
            ("input", "advisor") => node with { InputFrom = "input" },
            _ => node
        }).ToArray();
        var changed = plan with
        {
            Nodes = nodes,
            WorkflowVersionId = Guid.Empty
        };
        changed = changed with
        {
            WorkflowVersionId = DefinitionContent.Id(DefinitionContent.Encode(changed))
        };

        Assert.False(WorkflowPlanValidator.IsValid(changed));
    }

    [Theory]
    [InlineData("duplicate-member")]
    [InlineData("external-member")]
    [InlineData("member-next")]
    [InlineData("member-input")]
    [InlineData("join-bypass")]
    [InlineData("missing-member")]
    [InlineData("mapping-missing")]
    [InlineData("mapping-duplicate")]
    [InlineData("mapping-type")]
    [InlineData("mapping-unavailable")]
    [InlineData("mapping-unmapped-required")]
    [InlineData("max-calls")]
    public void RejectsInvalidParallelOrMappingContract(string fault)
    {
        var d = DefinitionsFixture.Read("refund-parallel");
        var nodes = d.Nodes.Select(n => (fault, n.Id) switch
        {
            ("duplicate-member", "fan-out") => n with { Branches = ["advisor", "advisor"] },
            ("external-member", "lookup") => n with { Next = "advisor" },
            ("member-next", "advisor") => n with { Next = "project-result" },
            ("member-input", "advisor") => n with { InputFrom = "reviewer" },
            ("join-bypass", "reviewer") => n with { Next = "finished" },
            ("missing-member", "fan-out") => n with { Branches = ["advisor", "absent"] },
            ("mapping-missing", "merge") => n with { Mappings = null },
            ("mapping-duplicate", "merge") => n with { Mappings = [.. n.Mappings!, n.Mappings![0]] },
            ("mapping-type", "merge") => n with { Mappings = n.Mappings!.Select(m => m.Target == "orderId" ? m with { Field = "refundable" } : m).ToArray() },
            ("mapping-unavailable", "project-result") => n with { Mappings = n.Mappings!.Select(m => m.Target == "advisor" ? m with { Source = "advisor", Field = "decision" } : m).ToArray() },
            ("mapping-unmapped-required", "merge") => n with { Mappings = n.Mappings!.Skip(1).ToArray() },
            _ => n
        }).ToArray();
        Assert.Throws<DefinitionException>(() => new WorkflowPlanCompiler().Compile(
            d with
            {
                Nodes = nodes,
                MaxModelCalls = fault == "max-calls" ? 1 : 2
            }, DefinitionsFixture.Capabilities()));
    }
}
