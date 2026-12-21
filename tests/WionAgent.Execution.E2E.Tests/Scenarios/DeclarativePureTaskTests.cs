using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Business.Sdk;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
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
            var (deployment, _) = await PublishRuleAsync(api, path);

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

    [E2EFact]
    public async Task RevocationAfterArtifactWritePreventsStepRelease()
    {
        using var tenant = await fixture.NewTenantAsync();
        await fixture.GrantFixtureOrganizationAdminAsync(tenant);
        await using var api = await fixture.StartAuthoringAsync(tenant, enableTasks: true);
        api.Authenticate("platform-admin");
        var scope = tenant.Scope;
        var path = $"v1/organizations/{scope.OrganizationId}/projects/{scope.ProjectId}";
        var (deployment, version) = await PublishRuleAsync(api, path);
        var runId = Guid.NewGuid();
        var input = JsonSerializer.SerializeToElement(new { orderId = "ORD-1", amount = 2500 });
        await Status(api.Client.PostAsJsonAsync(path + "/runs", new
        {
            runId, deploymentId = deployment, budgetUsd = 0, input
        }), HttpStatusCode.Accepted);
        var admitted = await tenant.Runs.AdmitDynamicAsync(runId, deployment, 0, input.GetRawText(), default);
        Assert.True(admitted.IsSuccess, admitted.Error?.Code);
        var activity = new BoundActivity(tenant, admitted.Value, Guid.NewGuid().ToString(), "check", "activity");
        await activity.BindAsync();
        Assert.True((await activity.Preparation.PrepareAsync(activity.Request, activity.Scope, default)).IsSuccess);
        var output = await activity.Artifacts.SaveAsync(activity.Scope, ExecutionIdentity.StepOutput(activity.Scope),
            """{"orderId":"ORD-1","decision":"eligible"}""", default);
        Assert.True(output.IsSuccess, output.Error?.Code);

        await Status(api.Client.PutAsJsonAsync(path + $"/tasks/versions/{version}/permission",
            new { enabled = false, expectedRevision = 2 }), HttpStatusCode.OK);
        var released = await activity.Journal.CompleteAsync(activity.Scope, new("completed", output.Value, null, null), default);
        Assert.True(released.IsSuccess, released.Error?.Code);
        Assert.Equal(new StepResult("failed", null, null, "task_release_denied"), released.Value);
        var run = (await tenant.Runs.InspectAsync(runId, default))!;
        ExecutionFixture.AssertAccounting(run, "failed", 0, 0);
        Assert.Equal("task_release_denied", run.Result?.ErrorCode);
        Assert.Null(await tenant.Runs.ReadAcceptedAsync(runId, output.Value, default));
    }

    private static async Task<(Guid Deployment, Guid Version)> PublishRuleAsync(AuthoringHarness api, string path)
    {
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
        var published = await Body(api.Client.PostAsJsonAsync(path + "/workflows/publish", new
        {
            workflow, taskVersions = new[] { new { versionId, digest = task.GetProperty("digest").GetString() } }
        }));
        return (published.GetProperty("deploymentId").GetGuid(), versionId);
    }
}
