using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Execution.E2E.Tests.Infrastructure;
using WionAgent.Workflow.Definitions;
using Xunit;
using static WionAgent.Execution.E2E.Tests.Scenarios.Governance.GovernanceTestApi;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class DeclarativeHttpTests(ExecutionFixture fixture)
{
    private const string Input = """{"type":"object","required":["orderId"],"properties":{"orderId":{"type":"string"}},"additionalProperties":false}""";
    private const string Output = """{"type":"object","required":["orderId","status"],"properties":{"orderId":{"type":"string"},"status":{"type":"string"}},"additionalProperties":false}""";

    [E2EFact]
    public async Task ApprovedMutationUsesOneDurableEffectAcrossTaskWorkerDeath()
    {
        await fixture.GrantFixtureOrganizationAdminAsync();
        await fixture.StartConsolidatedWorkerAsync(enableTasks: true);
        try
        {
            await using var api = await fixture.StartAuthoringAsync(enableTasks: true);
            api.Authenticate("platform-admin");
            var scope = fixture.Tenant.Scope;
            var path = $"v1/organizations/{scope.OrganizationId}/projects/{scope.ProjectId}";
            var settings = await api.Client.GetFromJsonAsync<Dictionary<string, JsonElement>>(path + "/settings");
            settings!["allowMutations"] = JsonSerializer.SerializeToElement(true);
            await Status(api.Client.PutAsJsonAsync(path + "/settings", settings), HttpStatusCode.OK);

            var read = Operation("orders.reference", "GET", "/task/order-reference/{orderId}", Input, true);
            var write = Operation("orders.review", "POST", "/task/orders/{orderId}/review", Output, false);
            var origin = new Uri(fixture.RegistryMcpEndpoint).GetLeftPart(UriPartial.Authority);
            var connection = await Body(api.Client.PostAsJsonAsync(path + "/connections", new HttpConnectionDefinition
            {
                ApiVersion = HttpConnectionDefinition.Version1, Name = "task-erp", Version = 1, Kind = "http", Origin = origin,
                Authentication = new() { Type = "bearer", CredentialRef = "task-test" }, Operations = [read, write]
            }));
            await Status(api.Client.PutAsJsonAsync(path + $"/connections/{connection.GetProperty("connectionId").GetGuid()}/credential",
                new { connectionVersionId = connection.GetProperty("connectionVersionId").GetGuid(), expectedRevision = 1,
                    secret = ExecutionFixture.TaskConnectorToken }), HttpStatusCode.OK);
            var readVersion = await PublishTaskAsync(read);
            var writeVersion = await PublishTaskAsync(write);

            var workflow = new WorkflowDefinition
            {
                Name = "review-order-task", Entrypoint = "lookup", InputSchema = Input, MaxModelCalls = 0, MaxCostUsd = 0,
                Nodes =
                [
                    new() { Id = "lookup", Type = "task", Uses = read.Reference, Next = "approval" },
                    new() { Id = "approval", Type = "approval", InputFrom = "lookup", ApprovalTimeoutSeconds = 30,
                        Cases = [new() { Value = "approve", Target = "review" }, new() { Value = "reject", Target = "rejected" }],
                        Default = "expired" },
                    new() { Id = "review", Type = "task", Uses = write.Reference, InputFrom = "lookup",
                        MutationApproval = "approval", Next = "done" },
                    new() { Id = "done", Type = "end", InputFrom = "review", Outcome = "recorded" },
                    new() { Id = "rejected", Type = "end", InputFrom = "lookup", Outcome = "rejected" },
                    new() { Id = "expired", Type = "end", InputFrom = "lookup", Outcome = "expired" }
                ]
            };
            var publication = await Body(api.Client.PostAsJsonAsync(path + "/workflows/publish",
                new { workflow, taskVersions = new[] { new { readVersion.versionId, readVersion.digest }, new { writeVersion.versionId, writeVersion.digest } } }));
            var deployment = publication.GetProperty("deploymentId").GetGuid();

            var invalid = await AdmitAsync(".");
            var invalidRun = await fixture.TerminalAsync(invalid);
            ExecutionFixture.AssertAccounting(invalidRun, "failed", 0, 0);
            Assert.Equal("http_task_mapping_denied", invalidRun.Result!.ErrorCode);
            Assert.Null(await fixture.ToolStateAsync(invalid, "lookup"));

            foreach (var order in new[] { "ORD-TASK-REDIRECT", "ORD-TASK-PLAIN" })
            {
                var refused = await AdmitAsync(order);
                ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(refused), "needs_reconciliation", 0, 0);
                Assert.Equal("unknown", await fixture.ToolStateAsync(refused, "lookup"));
                Assert.Equal((0L, 0L), await fixture.TaskReviewStatsAsync(order));
            }

            var rejected = await AdmitAsync("ORD-TASK-REJECT");
            await DecideAsync(rejected, "reject");
            Assert.Equal("rejected", (await fixture.TerminalAsync(rejected)).Result!.Outcome);
            Assert.Equal((0L, 0L), await fixture.TaskReviewStatsAsync("ORD-TASK-REJECT"));

            var accepted = await AdmitAsync("ORD-TASK-ACCEPT");
            await DecideAsync(accepted, "approve");
            var success = await fixture.TerminalAsync(accepted);
            ExecutionFixture.AssertAccounting(success, "completed", 0, 0);
            Assert.Equal("recorded", success.Result!.Outcome);
            Assert.Equal("confirmed", await fixture.ToolStateAsync(accepted, "review"));
            Assert.Equal((1L, 1L), await fixture.TaskReviewStatsAsync("ORD-TASK-ACCEPT"));

            var missingResponse = await AdmitAsync("ORD-TASK-UNKNOWN");
            await DecideAsync(missingResponse, "approve");
            ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(missingResponse), "needs_reconciliation", 0, 0);
            Assert.Equal("unknown", await fixture.ToolStateAsync(missingResponse, "review"));
            Assert.Equal((1L, 1L), await fixture.TaskReviewStatsAsync("ORD-TASK-UNKNOWN"));

            var delayed = await AdmitAsync("ORD-TASK-DELAY");
            await DecideAsync(delayed, "approve");
            await fixture.EventuallyAsync(async () =>
                (await fixture.TaskReviewStatsAsync("ORD-TASK-DELAY")).Records == 1 ? "committed" : null);
            await fixture.StopAsync("Task");
            fixture.Start("Task", enableTasks: true);
            ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(delayed), "needs_reconciliation", 0, 0);
            Assert.Equal("unknown", await fixture.ToolStateAsync(delayed, "review"));
            Assert.Equal((1L, 1L), await fixture.TaskReviewStatsAsync("ORD-TASK-DELAY"));

            await Status(api.Client.PutAsJsonAsync(path + $"/tasks/versions/{writeVersion.versionId}/permission",
                new { enabled = false, expectedRevision = 2 }), HttpStatusCode.OK);
            var denied = Guid.NewGuid();
            await Status(api.Client.PostAsJsonAsync(path + "/runs", new
            {
                runId = denied, deploymentId = deployment, budgetUsd = 0, input = new { orderId = "ORD-TASK-REVOKED" }
            }), HttpStatusCode.Forbidden);
            Assert.Null(await fixture.Tenant.Runs.InspectAsync(denied, default));

            async Task<Guid> AdmitAsync(string orderId)
            {
                var runId = Guid.NewGuid();
                await Status(api.Client.PostAsJsonAsync(path + "/runs", new
                {
                    runId, deploymentId = deployment, budgetUsd = 0, input = new { orderId }
                }), HttpStatusCode.Accepted);
                return runId;
            }

            async Task<(Guid versionId, string digest)> PublishTaskAsync(HttpOperationDefinition operation)
            {
                var draft = Guid.NewGuid();
                var definition = new TaskDefinition
                {
                    ApiVersion = TaskDefinition.Version1, Kind = "http", Name = operation.Name, Version = operation.Version,
                    InputSchema = operation.InputSchema, OutputSchema = operation.OutputSchema,
                    Spec = new()
                    {
                        ConnectionRef = "task-erp@1", OperationRef = operation.Reference,
                        PathParameters = new() { ["orderId"] = "orderId" }
                    }
                };
                await Status(api.Client.PostAsJsonAsync(path + "/tasks/drafts",
                    new { id = draft, expectedRevision = 0, definition }), HttpStatusCode.Created);
                var result = await Body(api.Client.PostAsJsonAsync(path + $"/tasks/{draft}/publish", new { expectedRevision = 1 }));
                var versionId = result.GetProperty("versionId").GetGuid();
                await Status(api.Client.PutAsJsonAsync(path + $"/tasks/versions/{versionId}/permission",
                    new { enabled = true, expectedRevision = 1 }), HttpStatusCode.OK);
                return (versionId, result.GetProperty("digest").GetString()!);
            }
        }
        finally { await fixture.RestoreDedicatedWorkersAsync(); }
    }

    private static HttpOperationDefinition Operation(string name, string method, string path, string output, bool readOnly) => new()
    {
        Name = name, Version = 1, Method = method, PathTemplate = path, ReadOnly = readOnly,
        IdempotencyProfile = readOnly ? null : "action-key-v1", TimeoutSeconds = 20,
        RequiredPathParameters = ["orderId"], InputSchema = Input, OutputSchema = output
    };

    private async Task DecideAsync(Guid run, string decision)
    {
        var gate = await fixture.PendingApprovalAsync(run);
        Assert.True((await fixture.Tenant.Approvals.DecideAsync(run, gate.NodeId, Guid.NewGuid(), decision, default)).IsSuccess);
    }
}
