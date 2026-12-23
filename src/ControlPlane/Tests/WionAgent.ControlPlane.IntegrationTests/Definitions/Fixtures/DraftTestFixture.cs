using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Persistence.Tests;
using WionAgent.Runtime.Abstractions.Execution;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Definitions.Fixtures;

internal sealed class DraftTestFixture(
    PlatformTestDatabase database,
    ControlHostFactory factory,
    IReadOnlyDictionary<string, string> tokens) : IAsyncDisposable
{
    internal string Project { get; } = ProjectPath(ControlTestDatabase.A1);

    internal static Guid DraftId => ControlTestDatabase.DraftId;

    internal static async Task<DraftTestFixture> StartAsync(
        PlatformTestPostgres postgres,
        CancellationToken cancellationToken)
    {
        var database = await postgres.CreateEmptyAsync(cancellationToken);
        var configuration = new NpgsqlConnectionStringBuilder(database.Control) { MaxPoolSize = 4 };
        var data = new ControlTestDatabase(database with
        {
            Control = configuration.ConnectionString
        });
        await data.PrepareAsync(cancellationToken);
        var tokens = ControlTestDatabase.CreateRoleTokens();
        return new DraftTestFixture(database, data.OpenHost(tokens), tokens);
    }

    internal static string ProjectPath(ProjectScope scope) =>
        $"/v1/organizations/{scope.OrganizationId}/projects/{scope.ProjectId}";

    internal WebApplicationFactory<Program> Intercept(IInterceptor interceptor) =>
        factory.WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services => services.AddSingleton(interceptor)));

    internal HttpClient Client(
        string role = "editor",
        WebApplicationFactory<Program>? host = null)
    {
        var client = (host ?? factory).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens[role]);
        return client;
    }

    internal async Task<JsonNode> AgentAsync(
        HttpClient client,
        string name,
        CancellationToken cancellationToken)
    {
        var example = await Body(client.GetAsync(Project + "/catalog/examples/refund-parallel", cancellationToken));
        var agent = JsonNode.Parse(example.GetProperty("agents")[0].GetRawText())!;
        agent["name"] = name;
        return agent;
    }

    internal static Task<HttpResponseMessage> PutAgentAsync(
        HttpClient client,
        string project,
        Guid id,
        long revision,
        JsonNode definition,
        CancellationToken cancellationToken) =>
        client.PutAsJsonAsync(
            project + "/drafts/agents",
            new
            {
                id,
                expectedRevision = revision,
                definition
            },
            cancellationToken);

    internal async Task<(DraftsRow Draft, AuditRow[] Audit)> ReadStateAsync(
        Guid id,
        ProjectScope scope,
        CancellationToken cancellationToken)
    {
        await using var request = factory.Services.CreateAsyncScope();
        request.ServiceProvider.GetRequiredService<ProjectScopeSelection>().Bind(scope);
        var context = request.ServiceProvider.GetRequiredService<ControlWriteDbContext>();
        var row = await context.Drafts
            .AsNoTracking()
            .SingleAsync(draft => draft.Id == id, cancellationToken);
        var audit = await context.Audit
            .AsNoTracking()
            .Where(entry => entry.TargetId == id)
            .OrderBy(entry => entry.CreatedAt)
            .ToArrayAsync(cancellationToken);
        return (row, audit);
    }

    internal async Task ExecuteOwnerAsync(
        string sql,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(database.Owner);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("org", ControlTestDatabase.A1.OrganizationId);
        command.Parameters.AddWithValue("project", ControlTestDatabase.A1.ProjectId);
        command.Parameters.AddWithValue("id", DraftId);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public ValueTask DisposeAsync() => factory.DisposeAsync();
}
