using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Execution.Tests.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class ControlPlaneToolReconciliationTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task ApiRecordsExternalAttestationWithoutResendingMutation()
    {
        await using var api = await fixture.StartAuthoringAsync();
        var projectPath = fixture.ProjectPath;
        api.Authenticate("operator");
        var runId = Guid.NewGuid();
        const string order = "ORD-API-RECONCILE";
        var admission = new
        {
            runId,
            deploymentId = fixture.Mutation,
            budgetUsd = 0,
            input = new
            {
                orderId = order
            }
        };
        await Status(api.Client.PostAsJsonAsync($"{projectPath}/runs", admission), HttpStatusCode.Accepted);
        var gate = await fixture.PendingApprovalAsync(runId);
        var decision = new
        {
            commandId = Guid.NewGuid(),
            decision = "approve",
            useUpdate = false
        };
        await Status(
            api.Client.PostAsJsonAsync($"{projectPath}/runs/{runId}/approvals/{gate.NodeId}/decision", decision),
            HttpStatusCode.NoContent);
        Assert.Equal("needs_reconciliation", (await fixture.TerminalAsync(runId)).Status);
        var pending = await api.Client.GetFromJsonAsync<JsonElement>($"{projectPath}/reconciliation/tools");
        Assert.Contains(pending.EnumerateArray(), r => r.GetProperty("runId").GetGuid() == runId);
        var proof = new
        {
            outcome = "confirmed_effect",
            evidenceId = "synthetic-confirmed-" + runId.ToString("N")
        };
        var path = $"{projectPath}/reconciliation/runs/{runId}/tools/record";
        await fixture.EventuallyAsync(async () =>
        {
            using var response = await api.Client.PostAsJsonAsync(path, proof);
            return response.StatusCode == HttpStatusCode.NoContent ? "recorded" : null;
        }, 25);
        await Status(api.Client.PostAsJsonAsync(path, proof), HttpStatusCode.NoContent);
        await Status(api.Client.PostAsJsonAsync(path, proof with
        {
            outcome = "no_effect"
        }), HttpStatusCode.Conflict);
        pending = await api.Client.GetFromJsonAsync<JsonElement>($"{projectPath}/reconciliation/tools");
        Assert.DoesNotContain(pending.EnumerateArray(), r => r.GetProperty("runId").GetGuid() == runId);
        Assert.Equal((1, 1), await fixture.MutationStatsAsync(order));
        Assert.Equal("needs_reconciliation", (await fixture.TerminalAsync(runId)).Status);
    }
}
