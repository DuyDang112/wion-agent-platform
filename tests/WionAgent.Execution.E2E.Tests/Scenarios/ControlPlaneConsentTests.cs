using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using WionAgent.Execution.Tests.Infrastructure;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.Execution.E2E.Tests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class ControlPlaneConsentTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task OperatorConsentAndRevocationViaApi()
    {
        await using var api = await fixture.StartAuthoringAsync();
        var projectPath = fixture.ProjectPath;
        api.Authenticate("operator");
        var id = Guid.NewGuid();
        var deploymentId = fixture.Conversation;
        var conversationsPath = $"{projectPath}/conversations";
        var consent = new
        {
            conversationId = id,
            deploymentId,
            consentAttested = false
        };
        await Status(api.Client.PostAsJsonAsync(conversationsPath, consent), HttpStatusCode.UnprocessableEntity);
        await Status(
            api.Client.PostAsJsonAsync(conversationsPath, consent with
            {
                consentAttested = true
            }),
            HttpStatusCode.NoContent);

        var admission = new
        {
            runId = Guid.Empty,
            deploymentId,
            budgetUsd = 0.05m,
            input = new
            {
                orderId = "ORD-1001"
            },
            conversationId = id
        };
        for (int i = 0; i < 2; i++)
        {
            var runId = Guid.NewGuid();
            await Status(
                api.Client.PostAsJsonAsync($"{projectPath}/runs", admission with
                {
                    runId = runId
                }),
                HttpStatusCode.Accepted);
            ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(runId), "completed", 1, 0.00184m);
        }
        var state = await api.Client.GetFromJsonAsync<JsonElement>($"{projectPath}/conversations/{id}");
        Assert.Equal(2, state.GetProperty("revision").GetInt64());
        Assert.True(state.GetProperty("consent").GetBoolean());
        await Status(api.Client.PostAsync($"{conversationsPath}/{id}/revoke", null), HttpStatusCode.NoContent);
        state = await api.Client.GetFromJsonAsync<JsonElement>($"{projectPath}/conversations/{id}");
        Assert.False(state.GetProperty("consent").GetBoolean());
        await Status(
            api.Client.PostAsJsonAsync($"{projectPath}/runs", admission with
            {
                runId = Guid.NewGuid()
            }),
            HttpStatusCode.Forbidden);
    }

    [E2EFact]
    public async Task KnowledgeRevocationViaApiPreservesImmutableManifest()
    {
        await using var api = await fixture.StartAuthoringAsync();
        var projectPath = fixture.ProjectPath;
        api.Authenticate("editor");
        const string example = "order-agent-collaboration";
        var bundle = await api.Client.GetFromJsonAsync<JsonElement>($"{projectPath}/catalog/examples/{example}");
        var workflow = fixture.Definitions.Read(example) with
        {
            Name = "acl-" + Guid.NewGuid().ToString("N")
        };
        var request = new
        {
            workflow,
            agents = bundle.GetProperty("agents"),
            provider = "mock"
        };
        api.Authenticate("publisher");
        var publish = await api.Client.PostAsJsonAsync($"{projectPath}/workflows/publish", request);
        Assert.True(publish.IsSuccessStatusCode, await publish.Content.ReadAsStringAsync());
        var id = (await publish.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deploymentId").GetGuid();
        var manifest = await api.Client.GetFromJsonAsync<JsonElement>($"{projectPath}/deployments/{id}");
        var documents = await api.Client.GetFromJsonAsync<JsonElement>($"{projectPath}/deployments/{id}/knowledge");
        var doc = Assert.Single(documents.EnumerateArray()).GetProperty("documentVersion").GetGuid();
        await Status(
            api.Client.PostAsync($"{projectPath}/deployments/{id}/knowledge/{doc}/revoke", null),
            HttpStatusCode.NoContent);
        var again = await api.Client.PostAsJsonAsync($"{projectPath}/workflows/publish", request);
        Assert.Equal(id, (await again.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("deploymentId").GetGuid());
        documents = await api.Client.GetFromJsonAsync<JsonElement>($"{projectPath}/deployments/{id}/knowledge");
        Assert.False(Assert.Single(documents.EnumerateArray()).GetProperty("enabled").GetBoolean());
        var newManifest = await api.Client.GetFromJsonAsync<JsonElement>($"{projectPath}/deployments/{id}");
        Assert.Equal(manifest.GetProperty("deployment").GetProperty("digest").GetString(),
            newManifest.GetProperty("deployment").GetProperty("digest").GetString());
        api.Authenticate("operator");
        var runId = Guid.NewGuid();
        var admission = new
        {
            runId,
            deploymentId = id,
            budgetUsd = 0.05m,
            input = new
            {
                orderId = "ORD-1001"
            }
        };
        await Status(api.Client.PostAsJsonAsync($"{projectPath}/runs", admission), HttpStatusCode.Accepted);
        ExecutionFixture.AssertAccounting(await fixture.TerminalAsync(runId), "failed", 0, 0m);
    }
}
