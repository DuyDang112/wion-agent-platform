using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using Xunit;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class ControlPlaneReconciliationTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task ApiSettlesUnknownModelWithoutDispatchAndConflictingProofFails()
    {
        await using var api = await fixture.StartAuthoringAsync();
        await fixture.StopAsync("Agent");
        fixture.Start("Agent", "second-unknown");
        try
        {
            api.Authenticate("operator");
            var runId = Guid.NewGuid();
            Assert.Equal(HttpStatusCode.Accepted, (await api.Client.PostAsJsonAsync("v1/runs",
                new { runId, deploymentId = fixture.Function, budgetUsd = 0.05m, input = new { orderId = "ORD-1001" } })).StatusCode);
            ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(runId), "needs_reconciliation", 2, 0.00184m, 0.00768m);
            var pending = await api.Client.GetFromJsonAsync<JsonElement>("v1/reconciliation/models");
            var call = Assert.Single(pending.EnumerateArray(), x => x.GetProperty("runId").GetGuid() == runId)
                .GetProperty("callId").GetGuid();
            var proof = new { inputTokens = 100L, outputTokens = 20L, cachedTokens = 0L, evidenceId = "synthetic-verified-usage" };
            var path = $"v1/reconciliation/runs/{runId}/models/{call}";
            await fixture.EventuallyAsync(async () =>
            {
                using var response = await api.Client.PostAsJsonAsync(path, proof);
                return response.StatusCode == HttpStatusCode.NoContent ? "settled" : null;
            }, 25);
            Assert.Equal(HttpStatusCode.NoContent, (await api.Client.PostAsJsonAsync(path, proof)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await api.Client.PostAsJsonAsync(path,
                new { inputTokens = 100L, outputTokens = 20L, cachedTokens = 0L, evidenceId = "changed-proof" })).StatusCode);
            var observed = await fixture.TerminalAsync(runId);
            Assert.Equal(2, observed.ModelCalls);
            Assert.Equal(0, observed.Reserved);
            Assert.True(observed.Spent > 0.00184m);
            Assert.Equal("needs_reconciliation", observed.Status);
        }
        finally { await fixture.StopAsync("Agent"); fixture.Start("Agent"); }
    }
}
