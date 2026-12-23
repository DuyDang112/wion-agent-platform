using Npgsql;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net;
using System.Text.Json;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.PostgreSql.Tenancy;
using WionAgent.Persistence.Tests;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Workflow.Definitions;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Deployment.Fixtures;

internal sealed record PublicationDraft(
    Guid Id,
    Guid AgentId,
    CapabilityDefinition Agent,
    AuthoringRequest Bundle,
    KnowledgeDocument Document);

internal sealed class PublicationFixture(
    PlatformTestDatabase database,
    ControlHostFactory host,
    IReadOnlyDictionary<string, string> tokens) : IAsyncDisposable
{
    internal static ProjectScope Scope => ControlTestDatabase.A1;

    internal static string Organization => $"/v1/organizations/{Scope.OrganizationId}";

    internal static string Project => $"{Organization}/projects/{Scope.ProjectId}";

    internal static async Task<PublicationFixture> StartAsync(
        PlatformTestPostgres postgres,
        CancellationToken cancellationToken)
    {
        var database = await postgres.CreateEmptyAsync(cancellationToken);
        var control = new NpgsqlConnectionStringBuilder(database.Control) { MaxPoolSize = 4 };
        database = database with
        {
            Control = control.ConnectionString
        };
        var seed = new ControlTestDatabase(database);
        await seed.PrepareAsync(cancellationToken);
        var tokens = ControlTestDatabase.CreateRoleTokens();
        return new PublicationFixture(database, seed.OpenHost(tokens), tokens);
    }

    internal HttpClient Client(string actor = "platform-admin")
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens[actor]);
        return client;
    }

    internal NpgsqlDataSource Runtime() => ScopedPostgresConnection.CreateDataSource(database.Runtime);

    internal async Task<NpgsqlConnection> OpenOwnerAsync(CancellationToken cancellationToken)
    {
        var connection = new NpgsqlConnection(database.Owner);
        await connection.OpenAsync(cancellationToken);
        return connection;
    }

    internal static NpgsqlCommand Command(
        NpgsqlConnection connection,
        string sql,
        NpgsqlTransaction? transaction = null)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddWithValue("org", Scope.OrganizationId);
        command.Parameters.AddWithValue("project", Scope.ProjectId);
        return command;
    }

    internal async Task<T> ScalarAsync<T>(
        string sql,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenOwnerAsync(cancellationToken);
        await using var command = Command(connection, sql);
        return (T)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    internal async Task ExecuteAsync(
        string sql,
        CancellationToken cancellationToken)
    {
        await using var connection = await OpenOwnerAsync(cancellationToken);
        await using var command = Command(connection, sql);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    internal async Task<PublicationDraft> CreateDraftAsync(
        HttpClient admin,
        Guid model,
        CancellationToken cancellationToken)
    {
        var agentId = Guid.NewGuid();
        var workflowId = Guid.NewGuid();
        var document = new KnowledgeDocument { Id = "p6-guide", Text = "Synthetic release verification." };
        const string schema = """{"type":"object","properties":{"orderId":{"type":"string"}},"required":["orderId"],"additionalProperties":false}""";
        var agent = new CapabilityDefinition
        {
            Name = "p6-reviewer",
            Version = 3,
            Kind = "agent",
            InputSchema = schema,
            OutputSchema = schema,
            Instruction = "Review the order.",
            ModelVersionId = model,
            AgentProfile = new AgentProfile { Knowledge = [document] }
        };
        var bundle = new AuthoringRequest
        {
            Workflow = new WorkflowDefinition
            {
                Name = "p6-publication",
                Version = 8,
                Entrypoint = "review",
                InputSchema = schema,
                MaxCostUsd = .1m,
                Nodes =
                [
                    new() { Id = "review", Type = "agent", Uses = agent.Reference, Next = "done" },
                    new() { Id = "done", Type = "end", InputFrom = "review", Outcome = "completed" }
                ]
            },
            AgentDrafts = [new DraftPin(agentId, 1)],
            Provider = "mock",
            ModelVersionId = model
        };
        await PutDraftAsync(admin, "agents", agentId, 0, agent, HttpStatusCode.Created, cancellationToken);
        await PutDraftAsync(admin, "workflows", workflowId, 0, bundle, HttpStatusCode.Created, cancellationToken);
        return new PublicationDraft(workflowId, agentId, agent, bundle, document);
    }

    internal static Task PutDraftAsync<T>(
        HttpClient client,
        string kind,
        Guid id,
        long revision,
        T definition,
        HttpStatusCode expected,
        CancellationToken cancellationToken) => Status(client.PutAsJsonAsync($"{Project}/drafts/{kind}",
            new
            {
                id,
                expectedRevision = revision,
                definition
            }, cancellationToken), expected);

    internal static Task<HttpResponseMessage> PublishAsync(
        HttpClient publisher,
        PublicationDraft draft,
        CancellationToken cancellationToken) => publisher.PostAsJsonAsync($"{Project}/drafts/{draft.Id}/publish",
            new
            {
                expectedRevision = 1
            }, cancellationToken);

    internal async Task<Guid> PublishWithRuntimeWriterAsync(
        PublicationDraft draft,
        CancellationToken cancellationToken)
    {
        await using var source = NpgsqlDataSource.Create(database.Owner);
        return await new WionAgent.Runtime.Infrastructure.Dynamic.DefinitionPublisher(source).PublishAsync(
            Scope, draft.Bundle.Workflow! with
            {
                Name = "p6-legacy-writer"
            }, [draft.Agent], "mock", cancellationToken);
    }

    internal static async Task<JsonElement> RegisterModelAsync(
        HttpClient admin,
        decimal rate,
        CancellationToken cancellationToken)
    {
        var model = await Body(admin.PostAsJsonAsync("/v1/platform/model-versions", new
        {
            provider = "mock",
            inputUsdPerToken = rate,
            outputUsdPerToken = .000004m,
            cachedInputUsdPerToken = 0m
        }, cancellationToken));
        var id = model.GetProperty("id").GetGuid();
        var grant = new
        {
            expectedRevision = 0,
            enabled = true
        };
        await Status(admin.PutAsJsonAsync($"{Organization}/model-entitlements/{id}", grant, cancellationToken),
            HttpStatusCode.NoContent);
        await Status(admin.PutAsJsonAsync($"{Project}/model-entitlements/{id}", grant, cancellationToken),
            HttpStatusCode.NoContent);
        return model;
    }

    internal Task<string> ReleaseStateAsync(CancellationToken cancellationToken) => ScalarAsync<string>("""
        SELECT jsonb_build_array(
           (SELECT count(*) FROM execution.published_versions WHERE org=@org AND project=@project),
           (SELECT count(*) FROM execution.definition_keys WHERE org=@org AND project=@project),
           (SELECT count(*) FROM execution.deployments WHERE org=@org AND project=@project),
           (SELECT count(*) FROM execution.deployment_access WHERE org=@org AND project=@project),
           (SELECT count(*) FROM execution.knowledge_access WHERE org=@org AND project=@project),
           (SELECT count(*) FROM control.drafts WHERE org=@org AND project=@project AND published_revision IS NOT NULL),
           (SELECT count(*) FROM control.audit WHERE org=@org AND project=@project AND action LIKE '%.published'),
           (SELECT count(*) FROM execution.outbox WHERE org=@org AND project=@project))::text
        """, cancellationToken);

    public ValueTask DisposeAsync() => host.DisposeAsync();
}
