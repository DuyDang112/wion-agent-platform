using WionAgent.ControlPlane.Definitions.Domain;
using WionAgent.Workflow.Definitions;
using Xunit;

namespace WionAgent.ControlPlane.Definitions.UnitTests;

public sealed class DraftGraphTests
{
    [Theory]
    [InlineData("end", true)]
    [InlineData("missing", false)]
    [InlineData(null, true)]
    public void ValidateReferences_TaskTarget_RejectsOnlyADanglingReference(
        string? next,
        bool expected)
    {
        var workflow = new WorkflowDefinition
        {
            Entrypoint = "task",
            Nodes =
            [
                new() { Id = "task", Type = "task", Next = next },
                new() { Id = "end", Type = "end", InputFrom = "task" }
            ]
        };

        var result = DraftGraph.ValidateReferences(workflow);
        Assert.Equal(expected, result.IsSuccess);
    }

    [Fact]
    public void ValidateReferences_UnknownInput_RejectsTheDraft()
    {
        var workflow = new WorkflowDefinition
        {
            Entrypoint = "end",
            Nodes = [new() { Id = "end", Type = "end", InputFrom = "missing" }]
        };

        Assert.Equal("definition_rejected", DraftGraph.ValidateReferences(workflow).Error!.Code);
    }
}
