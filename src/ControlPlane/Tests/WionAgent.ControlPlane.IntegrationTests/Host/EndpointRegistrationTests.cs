using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using System.Net.Http.Headers;
using System.Net;
using System.Text.Json;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.ControlPlane.Definitions.Features;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.PostgreSql.Reads;
using WionAgent.Persistence.Tests;
using WionAgent.Runtime.Abstractions.Execution;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Host;

[Collection(ControlPostgresCollection.Name)]
public sealed class EndpointRegistrationTests(PlatformTestPostgres postgres)
{
    private const string Route = "/v1/organizations/{org:guid}/projects/{project:guid}/drafts/{id:guid}";

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task StartHost_FourModules_ResolvesScopedHandlers()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var (_, fixture) = await PrepareAsync(deadline.Token);

        await using var host = fixture.OpenHost(ControlTestDatabase.CreateRoleTokens());
        using var client = host.CreateClient();
        await Status(client.GetAsync("/readyz"), HttpStatusCode.OK);

        var handlerType = typeof(GetAgentDraftEndpoint).Assembly.GetType(
            "WionAgent.ControlPlane.Definitions.Features.IGetAgentDraftHandler",
            throwOnError: true)!;
        Assert.True(handlerType.IsNotPublic);

        await using var first = host.Services.CreateAsyncScope();
        await using var second = host.Services.CreateAsyncScope();
        first.ServiceProvider.GetRequiredService<ProjectScopeSelection>().Bind(ControlTestDatabase.A1);
        second.ServiceProvider.GetRequiredService<ProjectScopeSelection>().Bind(ControlTestDatabase.B);

        var handler = Assert.Single(first.ServiceProvider.GetServices(handlerType));
        Assert.Same(handler, first.ServiceProvider.GetRequiredService(handlerType));
        Assert.NotSame(handler, second.ServiceProvider.GetRequiredService(handlerType));
        var firstContext = first.ServiceProvider.GetRequiredService<ControlReadDbContext>();
        Assert.Same(firstContext, first.ServiceProvider.GetRequiredService<ControlReadDbContext>());
        Assert.NotSame(firstContext, second.ServiceProvider.GetRequiredService<ControlReadDbContext>());
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task MapEndpoints_DraftRoute_RegistersExactlyOnce()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var (database, fixture) = await PrepareAsync(deadline.Token);
        var tokens = ControlTestDatabase.CreateRoleTokens();

        await using var host = fixture.OpenHost(tokens);
        using var client = host.CreateClient();
        var endpoints = host.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>();
        var matching = Assert.Single(endpoints, candidate => candidate.RoutePattern.RawText == Route &&
            candidate.Metadata.GetMetadata<IHttpMethodMetadata>()?.HttpMethods.Contains("GET") == true);
        Assert.Contains(matching.Metadata.GetOrderedMetadata<IAuthorizeData>(), item => item.Policy == "read");
        Assert.Equal(new[] { "Drafts" }, matching.Metadata.GetMetadata<ITagsMetadata>()!.Tags);
        Assert.Equal(typeof(DraftDetail), matching.Metadata.GetOrderedMetadata<IProducesResponseTypeMetadata>()
            .Single(item => item.StatusCode == 200).Type);

        var swagger = await Body(client.GetAsync("/swagger/v1/swagger.json"));
        var operation = swagger.GetProperty("paths")
            .GetProperty("/v1/organizations/{org}/projects/{project}/drafts/{id}")
            .GetProperty("get");
        var parameter = Assert.Single(operation.GetProperty("parameters").EnumerateArray());
        Assert.Equal("id", parameter.GetProperty("name").GetString());
        Assert.Equal("path", parameter.GetProperty("in").GetString());
        Assert.True(parameter.GetProperty("required").GetBoolean());
        Assert.Equal("uuid", parameter.GetProperty("schema").GetProperty("format").GetString());
        Assert.Equal(new[] { "200", "404" }, operation.GetProperty("responses").EnumerateObject()
            .Select(response => response.Name).Order(StringComparer.Ordinal));
        Assert.Equal($"#/components/schemas/{typeof(DraftDetail).FullName}",
            operation.GetProperty("responses").GetProperty("200").GetProperty("content")
                .GetProperty("application/json").GetProperty("schema").GetProperty("$ref").GetString());
        var schemas = swagger.GetProperty("components").GetProperty("schemas");
        Assert.Equal($"#/components/schemas/{typeof(DraftSummary).FullName}",
            schemas.GetProperty(typeof(DraftDetail).FullName!).GetProperty("properties")
                .GetProperty("draft").GetProperty("$ref").GetString());

        await using var owner = new NpgsqlConnection(database.Owner);
        await owner.OpenAsync(deadline.Token);
        await using var archive = new NpgsqlCommand("""
            UPDATE control.drafts SET archived=true,kind='task' WHERE org=@org AND project=@project AND id=@id
            """, owner);
        archive.Parameters.AddWithValue("org", ControlTestDatabase.A1.OrganizationId);
        archive.Parameters.AddWithValue("project", ControlTestDatabase.A1.ProjectId);
        archive.Parameters.AddWithValue("id", ControlTestDatabase.DraftId);
        Assert.Equal(1, await archive.ExecuteNonQueryAsync(deadline.Token));

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens["reader"]);
        var body = await Body(client.GetAsync(ControlTestDatabase.DraftRoute(ControlTestDatabase.A1)));
        Assert.Equal(ControlTestDatabase.DraftId, body.GetProperty("draft").GetProperty("id").GetGuid());
        Assert.Equal("task", body.GetProperty("draft").GetProperty("kind").GetString());
        Assert.True(body.GetProperty("draft").GetProperty("archived").GetBoolean());
        Assert.Equal(JsonValueKind.Object, body.GetProperty("definition").ValueKind);
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task GetDraft_AnonymousMissingOrUnauthorized_PreservesContract()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var (database, fixture) = await PrepareAsync(deadline.Token);
        var tokens = ControlTestDatabase.CreateRoleTokens();

        await using var host = fixture.OpenHost(tokens);
        using var client = host.CreateClient();
        var path = ControlTestDatabase.DraftRoute(ControlTestDatabase.A1);

        await Status(client.GetAsync(path), HttpStatusCode.Unauthorized);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens["reader"]);
        await Status(client.GetAsync(ControlTestDatabase.DraftRoute(ControlTestDatabase.B)), HttpStatusCode.Forbidden);
        var missing = await Body(client.GetAsync(path.Replace(
            ControlTestDatabase.DraftId.ToString(), Guid.Empty.ToString(), StringComparison.Ordinal)),
            HttpStatusCode.NotFound);
        Assert.Equal("resource_not_found", missing.GetProperty("title").GetString());
        Assert.Equal("resource_not_found", missing.GetProperty("code").GetString());

        await using var owner = new NpgsqlConnection(database.Owner);
        await owner.OpenAsync(deadline.Token);
        await using var deactivate = new NpgsqlCommand("""
            UPDATE execution.projects SET active=false WHERE org=@org AND project=@project
            """, owner);
        deactivate.Parameters.AddWithValue("org", ControlTestDatabase.A1.OrganizationId);
        deactivate.Parameters.AddWithValue("project", ControlTestDatabase.A1.ProjectId);
        Assert.Equal(1, await deactivate.ExecuteNonQueryAsync(deadline.Token));

        var inactive = await Body(client.GetAsync(path), HttpStatusCode.Forbidden);
        Assert.Equal("project_inactive", inactive.GetProperty("code").GetString());
        Assert.False(inactive.TryGetProperty("definition", out _));
    }

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task Startup_RuntimeRole_CannotApplyDdl()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var (database, fixture) = await PrepareAsync(deadline.Token);

        var roles = new[] { (database.Control, "control"), (database.Runtime, "execution") };
        foreach (var (connectionString, schema) in roles)
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(deadline.Token);
            await using var ddl = new NpgsqlCommand($"CREATE TABLE {schema}.p2_ddl_probe(id integer)", connection);
            var failure = await Assert.ThrowsAsync<PostgresException>(() => ddl.ExecuteNonQueryAsync(deadline.Token));
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
        }

        var tokens = ControlTestDatabase.CreateRoleTokens();
        await using var host = fixture.OpenHost(tokens);
        using var client = host.CreateClient();
        await Status(client.GetAsync("/readyz"), HttpStatusCode.OK);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens["reader"]);
        await Status(client.GetAsync(ControlTestDatabase.DraftRoute(ControlTestDatabase.A1)), HttpStatusCode.OK);
        await database.VerifyAsync(deadline.Token);
    }

    private async Task<(PlatformTestDatabase Database, ControlTestDatabase Fixture)> PrepareAsync(CancellationToken ct)
    {
        var database = await postgres.CreateEmptyAsync(ct);
        var fixture = new ControlTestDatabase(database);
        await fixture.PrepareAsync(ct);
        return (database, fixture);
    }
}
