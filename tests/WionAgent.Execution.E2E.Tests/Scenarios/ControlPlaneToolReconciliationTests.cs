using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class ControlPlaneToolReconciliationTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task ApiRecordsExternalAttestationWithoutResendingMutation()
    {
        await using var api = await fixture.StartAuthoringAsync();
        api.Authenticate("operator");
        var runId = Guid.NewGuid();
        const string order = "ORD-API-RECONCILE";
        Assert.Equal(HttpStatusCode.Accepted, (await api.Client.PostAsJsonAsync("v1/runs",
            new { runId, deploymentId = fixture.Mutation, budgetUsd = 0, input = new { orderId = order } })).StatusCode);
        var gate = await fixture.PendingApprovalAsync(runId);
        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.PostAsJsonAsync($"v1/runs/{runId}/approvals/{gate.NodeId}/decision",
            new { commandId = Guid.NewGuid(), decision = "approve", useUpdate = false })).StatusCode);
        Assert.Equal("needs_reconciliation", (await fixture.TerminalAsync(runId)).Status);
        var pending = await api.Client.GetFromJsonAsync<JsonElement>("v1/reconciliation/tools");
        Assert.Contains(pending.EnumerateArray(), r => r.GetProperty("runId").GetGuid() == runId);
        var proof = new { outcome = "confirmed_effect", evidenceId = "synthetic-confirmed-" + runId.ToString("N") };
        var path = $"v1/reconciliation/runs/{runId}/tools/record";
        await fixture.EventuallyAsync(async () =>
        {
            using var response = await api.Client.PostAsJsonAsync(path, proof);
            return response.StatusCode == HttpStatusCode.NoContent ? "recorded" : null;
        }, 25);
        Assert.Equal(HttpStatusCode.NoContent, (await api.Client.PostAsJsonAsync(path, proof)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await api.Client.PostAsJsonAsync(path, new { outcome = "no_effect", proof.evidenceId })).StatusCode);
        pending = await api.Client.GetFromJsonAsync<JsonElement>("v1/reconciliation/tools");
        Assert.DoesNotContain(pending.EnumerateArray(), r => r.GetProperty("runId").GetGuid() == runId);
        Assert.Equal((1, 1), await fixture.MutationStatsAsync(order));
        Assert.Equal("needs_reconciliation", (await fixture.TerminalAsync(runId)).Status);
    }
}
