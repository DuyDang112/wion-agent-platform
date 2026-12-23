using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Execution.Tests.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class ControlPlaneRunTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task ApiAdmissionDuplicateCommandsAndAcceptedOutput()
    {
        await using var api = await fixture.StartAuthoringAsync();
        var projectPath = fixture.ProjectPath;
        var runsPath = $"{projectPath}/runs";
        var run = Guid.NewGuid();
        var request = new
        {
            runId = run,
            deploymentId = fixture.Collaboration,
            budgetUsd = 0.05m,
            input = new { orderId = "ORD-1001" }
        };
        api.Authenticate("reader");
        await Status(api.Client.PostAsJsonAsync(runsPath, request), HttpStatusCode.Forbidden);

        api.Authenticate("operator");
        var admissions = Enumerable.Range(0, 4)
            .Select(_ => Status(api.Client.PostAsJsonAsync(runsPath, request), HttpStatusCode.Accepted));
        await Task.WhenAll(admissions);
        var conflictingRequest = request with { input = new { orderId = "ORD-1002" } };
        await Status(api.Client.PostAsJsonAsync(runsPath, conflictingRequest), HttpStatusCode.Conflict);

        var terminal = await fixture.TerminalAsync(run);
        ExecutionFixture.AssertAccounting(terminal, "completed", 3, 0.00552m);
        var status = await api.Client.GetFromJsonAsync<JsonElement>($"{projectPath}/runs/{run}");
        Assert.Equal("completed", status.GetProperty("status").GetString());
        var output = await api.Client.GetFromJsonAsync<JsonElement>($"{projectPath}/runs/{run}/output");
        Assert.Equal("refund-policy@1", output.GetProperty("citation").GetString());
        var tools = await api.Client.GetFromJsonAsync<JsonElement>($"{projectPath}/runs/{run}/tools");
        Assert.Single(tools.EnumerateArray());
        var runs = await api.Client.GetFromJsonAsync<JsonElement>($"{projectPath}/runs?limit=100");
        Assert.Contains(runs.EnumerateArray(), r => r.GetProperty("runId").GetGuid() == run);
        var ledger = await api.Client.GetFromJsonAsync<JsonElement>($"{projectPath}/finops/runs/{run}/ledger");
        Assert.Equal(0.00552m, ledger.EnumerateArray().Sum(r => r.GetProperty("spentDelta").GetDecimal()));
        Assert.Equal(0m, ledger.EnumerateArray().Sum(r => r.GetProperty("reservedDelta").GetDecimal()));
        var budget = await api.Client.GetFromJsonAsync<JsonElement>($"{projectPath}/finops/budget");
        Assert.Equal(50m, budget.GetProperty("limitUsd").GetDecimal());
        api.Authenticate("reader");
        await Status(api.Client.GetAsync($"{runsPath}/{run}/output"), HttpStatusCode.Forbidden);
    }

    [E2EFact]
    public async Task ApiApprovalUpdateAndCancellationAreDurable()
    {
        await using var api = await fixture.StartAuthoringAsync();
        var projectPath = fixture.ProjectPath;
        api.Authenticate("operator");
        var run = Guid.NewGuid();
        var admission = new
        {
            runId = run,
            deploymentId = fixture.Approval,
            budgetUsd = 0.05m,
            input = new { orderId = "ORD-1001" }
        };
        await Status(api.Client.PostAsJsonAsync($"{projectPath}/runs", admission), HttpStatusCode.Accepted);
        var gate = await fixture.PendingApprovalAsync(run);
        var approvals = await api.Client.GetFromJsonAsync<JsonElement>($"{projectPath}/runs/{run}/approvals");
        Assert.Contains(approvals.EnumerateArray(), r => r.GetProperty("nodeId").GetString() == gate.NodeId);
        var decision = new { commandId = Guid.NewGuid(), decision = "approve", useUpdate = true };
        var path = $"{projectPath}/runs/{run}/approvals/{gate.NodeId}/decision";
        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.PostAsJsonAsync(path, decision)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.PostAsJsonAsync(path, decision)).StatusCode);
        Assert.Equal("approved", (await fixture.TerminalAsync(run)).Result!.Outcome);
        var second = Guid.NewGuid();
        await Status(
            api.Client.PostAsJsonAsync($"{projectPath}/runs", admission with { runId = second }),
            HttpStatusCode.Accepted);
        await fixture.PendingApprovalAsync(second);
        var cancel = new { commandId = Guid.NewGuid() };
        var cancelPath = $"{projectPath}/runs/{second}/cancel";
        await Status(api.Client.PostAsJsonAsync(cancelPath, cancel), HttpStatusCode.NoContent);
        await Status(api.Client.PostAsJsonAsync(cancelPath, cancel), HttpStatusCode.NoContent);
        Assert.Equal("canceled", (await fixture.TerminalAsync(second)).Status);
    }
}
