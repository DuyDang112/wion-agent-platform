using WionAgent.Business.OrderManagement;
using WionAgent.Business.Sdk;
using WionAgent.Workflow.Planning;
using WionAgent.Workflow.Planning.Workflows;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Serialization;
using Xunit;

namespace WionAgent.Workflow.UnitTests.Compiler;

public sealed class SequentialGraphTests
{
    private static BusinessDefinitions Module()
    {
        var definitions = new BusinessDefinitions();
        new OrderManagementModule().ConfigureDefinitions(definitions);
        return definitions;
    }

    [Fact]
    public void SameGraphRegardlessOfAuthoringOrder()
    {
        var module = Module();
        var doc = module.Workflows.Single();
        var compiler = new WorkflowPlanCompiler();
        var first = compiler.Compile(doc, module.Capabilities);
        var second = compiler.Compile(doc with { Nodes = doc.Nodes.Reverse().ToArray(), MaxCostUsd = 1.00m }, module.Capabilities);
        Assert.Equal(DefinitionContent.Encode(first), DefinitionContent.Encode(second));
    }

    [Fact]
    public void YamlAndSdkCompileToIdenticalPlan()
    {
        var module = Module();
        var path = Path.Combine(AppContext.BaseDirectory, "Definitions", "workflows", "refund-dynamic.yaml");
        var yaml = YamlDefinitionReader.ReadWorkflow(File.ReadAllText(path));
        var compiler = new WorkflowPlanCompiler();
        Assert.Equal(DefinitionContent.Encode(compiler.Compile(module.Workflows.Single(), module.Capabilities)),
            DefinitionContent.Encode(compiler.Compile(yaml, module.Capabilities)));
    }

    [Theory]
    [InlineData("cycle")]
    [InlineData("missing-target")]
    [InlineData("missing-pin")]
    [InlineData("incompatible-schema")]
    [InlineData("model-cap")]
    [InlineData("unknown-node")]
    [InlineData("unreachable")]
    [InlineData("self-input")]
    public void RejectInvalidGraph(string fault)
    {
        var module = Module();
        var doc = module.Workflows.Single();
        var nodes = doc.Nodes.ToArray();
        switch (fault)
        {
            case "cycle": nodes[0] = nodes[0] with { Next = nodes[0].Id }; break;
            case "missing-target": nodes[0] = nodes[0] with { Next = "missing" }; break;
            case "missing-pin": nodes[0] = nodes[0] with { Uses = "unregistered@1" }; break;
            case "incompatible-schema": nodes[1] = nodes[1] with { InputFrom = "input" }; break;
            case "model-cap": doc = doc with { MaxModelCalls = 0 }; break;
            case "unknown-node": nodes[0] = nodes[0] with { Type = "shell-exec" }; break;
            case "unreachable": nodes = [.. nodes, new() { Id = "unreachable", Type = "end", InputFrom = "advice", Outcome = "done" }]; break;
            case "self-input": nodes[0] = nodes[0] with { InputFrom = nodes[0].Id }; break;
        }
        Assert.Throws<DefinitionException>(() => new WorkflowPlanCompiler().Compile(doc with { Nodes = nodes }, module.Capabilities));
    }

    [Fact]
    public void RejectsUnvalidatedBranchDependency()
    {
        var module = Module();
        var doc = module.Workflows.Single();
        var nodes = doc.Nodes.Where(n => n.Id != "eligible" && n.Id != "ineligible" && n.Id != "review")
            .Select(n => n.Id == "route"
                ? n with { Cases = [new() { Value = "eligible", Target = "advice-two" }], Default = "join" }
                : n).ToList();
        nodes.Add(new() { Id = "advice-two", Type = "agent", Uses = "orders.refund-advisor@1", InputFrom = "lookup", Next = "join" });
        nodes.Add(new() { Id = "join", Type = "end", InputFrom = "advice-two", Outcome = "done" });
        var error = Assert.Throws<DefinitionException>(() => new WorkflowPlanCompiler().Compile(
            doc with { Nodes = nodes.ToArray(), MaxModelCalls = 2 }, module.Capabilities));
        Assert.Contains("Input not guaranteed", error.Message);
    }
}
