using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class ControlPlaneRunTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task ApiAdmissionDuplicateCommandsAndAcceptedOutput()
    {
        await using var api = await fixture.StartAuthoringAsync();
        var run = Guid.NewGuid();
        var request = new { runId = run, deploymentId = fixture.Collaboration, budgetUsd = 0.05m, input = new { orderId = "ORD-1001" } };
        api.Authenticate("reader");
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client.PostAsJsonAsync("v1/runs", request)).StatusCode);
        api.Authenticate("operator");
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => api.Client.PostAsJsonAsync("v1/runs", request)));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.Accepted, r.StatusCode));
        Assert.Equal(HttpStatusCode.Conflict, (await api.Client.PostAsJsonAsync("v1/runs", new { runId = run, deploymentId = fixture.Collaboration, budgetUsd = 0.05m, input = new { orderId = "ORD-1002" } })).StatusCode);
        var terminal = await fixture.TerminalAsync(run);
        ExecutionFixture.AssertAccounting(terminal, "completed", 3, 0.00552m);
        var status = await api.Client.GetFromJsonAsync<JsonElement>($"v1/runs/{run}");
        Assert.Equal("completed", status.GetProperty("status").GetString());
        var output = await api.Client.GetFromJsonAsync<JsonElement>($"v1/runs/{run}/output");
        Assert.Equal("refund-policy@1", output.GetProperty("citation").GetString());
        var tools = await api.Client.GetFromJsonAsync<JsonElement>($"v1/runs/{run}/tools");
        Assert.Single(tools.EnumerateArray());
        var runs = await api.Client.GetFromJsonAsync<JsonElement>("v1/runs?limit=100");
        Assert.Contains(runs.EnumerateArray(), r => r.GetProperty("runId").GetGuid() == run);
        var ledger = await api.Client.GetFromJsonAsync<JsonElement>($"v1/finops/runs/{run}/ledger");
        Assert.Equal(0.00552m, ledger.EnumerateArray().Sum(r => r.GetProperty("spentDelta").GetDecimal()));
        Assert.Equal(0m, ledger.EnumerateArray().Sum(r => r.GetProperty("reservedDelta").GetDecimal()));
        var budget = await api.Client.GetFromJsonAsync<JsonElement>("v1/finops/budget");
        Assert.Equal(50m, budget.GetProperty("limitUsd").GetDecimal());
        api.Authenticate("reader");
        Assert.Equal(HttpStatusCode.Forbidden, (await api.Client.GetAsync($"v1/runs/{run}/output")).StatusCode);
    }

    [E2EFact]
    public async Task ApiApprovalUpdateAndCancellationAreDurable()
    {
        await using var api = await fixture.StartAuthoringAsync();
        api.Authenticate("operator");
        var run = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Accepted, (await api.Client.PostAsJsonAsync("v1/runs",
            new { runId = run, deploymentId = fixture.Approval, budgetUsd = 0.05m, input = new { orderId = "ORD-1001" } })).StatusCode);
        var gate = await fixture.PendingApprovalAsync(run);
        var approvals = await api.Client.GetFromJsonAsync<JsonElement>($"v1/runs/{run}/approvals");
        Assert.Contains(approvals.EnumerateArray(), r => r.GetProperty("nodeId").GetString() == gate.NodeId);
        var decision = new { commandId = Guid.NewGuid(), decision = "approve", useUpdate = true };
        var path = $"v1/runs/{run}/approvals/{gate.NodeId}/decision";
        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.PostAsJsonAsync(path, decision)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.PostAsJsonAsync(path, decision)).StatusCode);
        Assert.Equal("approved", (await fixture.TerminalAsync(run)).Result!.Outcome);
        var second = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Accepted, (await api.Client.PostAsJsonAsync("v1/runs",
            new { runId = second, deploymentId = fixture.Approval, budgetUsd = 0.05m, input = new { orderId = "ORD-1001" } })).StatusCode);
        await fixture.PendingApprovalAsync(second);
        var cancel = new { commandId = Guid.NewGuid() };
        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.PostAsJsonAsync($"v1/runs/{second}/cancel", cancel)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.PostAsJsonAsync($"v1/runs/{second}/cancel", cancel)).StatusCode);
        Assert.Equal("canceled", (await fixture.TerminalAsync(second)).Status);
    }
}
