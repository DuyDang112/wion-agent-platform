using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Business.Sdk;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using WionAgent.Workflow.Definitions;
using Xunit;
using static WionAgent.Execution.E2E.Tests.Scenarios.Governance.GovernanceTestApi;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class DeclarativePureTaskTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task RulesProduceDeterministicArtifactsWithoutModelOrLegacyModule()
    {
        await fixture.GrantFixtureOrganizationAdminAsync();
        await fixture.StartConsolidatedWorkerAsync(enableTasks: true, legacyOrderModule: false);
        try
        {
            await using var api = await fixture.StartAuthoringAsync(enableTasks: true);
            api.Authenticate("platform-admin");
            var scope = fixture.Tenant.Scope;
            var path = $"v1/organizations/{scope.OrganizationId}/projects/{scope.ProjectId}";
            const string inputSchema = """{"type":"object","required":["orderId","amount"],"properties":{"orderId":{"type":"string"},"amount":{"type":"integer"}},"additionalProperties":false}""";
            const string outputSchema = """{"type":"object","required":["orderId","decision"],"properties":{"orderId":{"type":"string"},"decision":{"type":"string"}},"additionalProperties":false}""";
            var definition = new TaskDefinition
            {
                ApiVersion = TaskDefinition.Version1, Name = "orders.pure-check", Kind = "rule", Version = 1,
                InputSchema = inputSchema, OutputSchema = outputSchema,
                Spec = new()
                {
                    Expression = new() { Field = "amount", Operator = "lessThanOrEqual", Value = JsonSerializer.SerializeToElement(2500) },
                    CopyFields = new() { ["orderId"] = "orderId" },
                    OnTrue = new() { ["decision"] = JsonSerializer.SerializeToElement("eligible") },
                    OnFalse = new() { ["decision"] = JsonSerializer.SerializeToElement("ineligible") }
                }
            };
            var draftId = Guid.NewGuid();
            await Status(api.Client.PostAsJsonAsync(path + "/tasks/drafts",
                new { id = draftId, expectedRevision = 0, definition }), HttpStatusCode.Created);
            var task = await Body(api.Client.PostAsJsonAsync(path + $"/tasks/{draftId}/publish", new { expectedRevision = 1 }));
            var versionId = task.GetProperty("versionId").GetGuid();
            await Status(api.Client.PutAsJsonAsync(path + $"/tasks/versions/{versionId}/permission",
                new { enabled = true, expectedRevision = 1 }), HttpStatusCode.OK);
            var workflow = new WorkflowBuilder("pure-task-proof", 1, inputSchema, "check").Budget(0, 0)
                .Task("check", definition.Reference, "input", "end").End("end", "check", "completed").Build();
            var deployment = (await Body(api.Client.PostAsJsonAsync(path + "/workflows/publish", new
            {
                workflow, taskVersions = new[] { new { versionId, digest = task.GetProperty("digest").GetString() } }
            }))).GetProperty("deploymentId").GetGuid();

            var first = await ExecuteAsync(2500, "eligible");
            Assert.Equal(first, await ExecuteAsync(2500, "eligible"));
            Assert.NotEqual(first, await ExecuteAsync(2501, "ineligible"));

            async Task<string> ExecuteAsync(int amount, string decision)
            {
                var runId = Guid.NewGuid();
                var admission = new { runId, deploymentId = deployment, budgetUsd = 0, input = new { orderId = "ORD-1", amount } };
                await Status(api.Client.PostAsJsonAsync(path + "/runs", admission), HttpStatusCode.Accepted);
                await Status(api.Client.PostAsJsonAsync(path + "/runs", admission), HttpStatusCode.Accepted);
                ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(runId), "completed", 0, 0);
                var output = await api.Client.GetFromJsonAsync<JsonElement>(path + $"/runs/{runId}/output");
                Assert.Equal(decision, output.GetProperty("decision").GetString());
                Assert.Equal("ORD-1", output.GetProperty("orderId").GetString());
                return output.GetRawText();
            }
        }
        finally { await fixture.RestoreDedicatedWorkersAsync(); }
    }
}
