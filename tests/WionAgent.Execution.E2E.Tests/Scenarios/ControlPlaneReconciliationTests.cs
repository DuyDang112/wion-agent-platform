using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Execution.Tests.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class ControlPlaneReconciliationTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task ApiSettlesUnknownModelWithoutDispatchAndConflictingProofFails()
    {
        await using var api = await fixture.StartAuthoringAsync();
        var projectPath = fixture.ProjectPath;
        await fixture.StopAsync("Agent");
        fixture.Start("Agent", "second-unknown");
        try
        {
            api.Authenticate("operator");
            var runId = Guid.NewGuid();
            var admission = new
            {
                runId,
                deploymentId = fixture.Function,
                budgetUsd = 0.05m,
                input = new { orderId = "ORD-1001" }
            };
            await Status(api.Client.PostAsJsonAsync($"{projectPath}/runs", admission), HttpStatusCode.Accepted);
            var terminal = await fixture.TerminalAsync(runId);
            ExecutionFixture.AssertAccounting(terminal, "needs_reconciliation", 2, 0.00184m, 0.00768m);
            var pending = await api.Client.GetFromJsonAsync<JsonElement>($"{projectPath}/reconciliation/models");
            var call = Assert.Single(pending.EnumerateArray(), x => x.GetProperty("runId").GetGuid() == runId)
                .GetProperty("callId").GetGuid();
            var proof = new
            {
                inputTokens = 100L,
                outputTokens = 20L,
                cachedTokens = 0L,
                evidenceId = "synthetic-verified-usage"
            };
            var path = $"{projectPath}/reconciliation/runs/{runId}/models/{call}";
            await fixture.EventuallyAsync(async () =>
            {
                using var response = await api.Client.PostAsJsonAsync(path, proof);
                return response.StatusCode == HttpStatusCode.NoContent ? "settled" : null;
            }, 25);
            await Status(api.Client.PostAsJsonAsync(path, proof), HttpStatusCode.NoContent);
            await Status(
                api.Client.PostAsJsonAsync(path, proof with { evidenceId = "changed-proof" }),
                HttpStatusCode.Conflict);
            var observed = await fixture.TerminalAsync(runId);
            Assert.Equal(2, observed.ModelCalls);
            Assert.Equal(0, observed.Reserved);
            Assert.True(observed.Spent > 0.00184m);
            Assert.Equal("needs_reconciliation", observed.Status);
        }
        finally { await fixture.StopAsync("Agent"); fixture.Start("Agent"); }
    }
}
