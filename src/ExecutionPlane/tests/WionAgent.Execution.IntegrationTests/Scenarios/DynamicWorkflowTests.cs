using System.Text.Json;
using WionAgent.Execution.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class DynamicWorkflowTests(ExecutionFixture fixture)
{
    [E2ETheory]
    [InlineData("ORD-1001", "eligible")]
    [InlineData("ORD-1002", "ineligible")]
    public async Task ExecutesPinnedSequentialBranch(string order, string outcome)
    {
        var start = await fixture.AdmitAsync(fixture.Sequential, input: JsonSerializer.Serialize(new
        {
            orderId = order
        }));
        Assert.Equal(DynamicExecution.WorkflowType, start.WorkflowType);
        var result = await fixture.TerminalAsync(start.RunId);
        ExecutionFixture.AssertAccounting(result, "completed", 1, 0.00184m);
        Assert.Equal(outcome, result.Result!.Outcome);
        var steps = await fixture.Tenant.Steps.ReadAsync(start.RunId, default);
        Assert.Equal(4, steps.Count);
        Assert.Contains(steps, s => s.NodeId == outcome && s.State == "completed");
    }

    [E2ETheory]
    [InlineData("ORD-1001", "eligible")]
    [InlineData("ORD-1002", "ineligible")]
    public async Task ReviewerWorkflowUsesTheCustomOrderLookup(string order, string outcome)
    {
        var start = await fixture.AdmitAsync(fixture.Reviewer, input: JsonSerializer.Serialize(new
        {
            orderId = order
        }));
        var result = await fixture.TerminalAsync(start.RunId);
        ExecutionFixture.AssertAccounting(result, "completed", 1, 0.00184m);
        Assert.Equal(outcome, result.Result!.Outcome);
        Assert.Null(await fixture.ToolStateAsync(start.RunId, "lookup"));
    }

    [E2EFact]
    public async Task ForkJoinMapsTwoVerifiedAgentOutputs()
    {
        var start = await fixture.AdmitAsync(fixture.Parallel);
        var result = await fixture.TerminalAsync(start.RunId);
        ExecutionFixture.AssertAccounting(result, "completed", 2, 0.00368m);
        Assert.Equal("review-ready", result.Result!.Outcome);
        var json = await fixture.Tenant.Runs.ReadAcceptedAsync(start.RunId, result.Result.Output!, default);
        using var doc = JsonDocument.Parse(json!);
        Assert.Equal("ORD-1001", doc.RootElement.GetProperty("orderId").GetString());
        Assert.Equal("eligible", doc.RootElement.GetProperty("advisor").GetString());
        Assert.Equal("eligible", doc.RootElement.GetProperty("reviewer").GetString());
        var steps = await fixture.Tenant.Steps.ReadAsync(start.RunId, default);
        Assert.Equal(7, steps.Count);
        Assert.All(steps, s => Assert.Equal("completed", s.State));
    }

    [E2EFact]
    public async Task InvalidAdmissionNeverSchedulesWorkflow()
    {
        var result = await fixture.Tenant.Runs.AdmitDynamicAsync(Guid.NewGuid(), fixture.Parallel, 0.05m, """{"wrong":true}""", default);
        Assert.False(result.IsSuccess);
        Assert.Equal("dynamic_admission_invalid", result.Error!.Code);

        var run = Guid.NewGuid();
        var bootstrap = await fixture.Tenant.Runs.AdmitDynamicAsync(run, BootstrapProviderProfiles.MockDeploymentId,
            0.05m, ExecutionFixture.Eligible, default);
        Assert.Equal("dynamic_deployment_required", bootstrap.Error?.Code);
        Assert.Null(await fixture.Tenant.Runs.InspectAsync(run, default));
    }
}
