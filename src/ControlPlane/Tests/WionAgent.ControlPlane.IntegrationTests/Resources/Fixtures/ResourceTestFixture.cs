using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net;
using System.Text.Json;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.Tests;
using WionAgent.Workflow.Definitions;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Resources.Fixtures;

internal sealed class ResourceTestFixture(
    PlatformTestDatabase database,
    ControlHostFactory host,
    IReadOnlyDictionary<string, string> tokens) : IAsyncDisposable
{
    internal const string Canary = "p4-test-only-never-in-logs-credential-canary";

    internal static ResourceTestEnvironment HttpEnvironment()
    {
        var environment = new ResourceTestEnvironment();
        environment.Set("WION_TASK_HTTP_ORIGINS", Origin);
        return environment;
    }

    internal const string Origin = "https://p4.example.invalid";

    internal const string Input = """
        {"type":"object","required":["orderId"],"properties":{"orderId":{"type":"string"}},"additionalProperties":false}
        """;

    internal const string Output = """
        {"type":"object","required":["status"],"properties":{"status":{"type":"string"}},"additionalProperties":false}
        """;

    internal static string Project => Route(ControlTestDatabase.A1);

    internal static string Sibling => Route(ControlTestDatabase.A2);

    internal static string Organization => $"/v1/organizations/{ControlTestDatabase.A1.OrganizationId}";

    internal async Task<JsonElement> PublishAsync(
        HttpClient client,
        HttpConnectionDefinition request,
        CancellationToken cancellationToken) =>
        await Body(client.PostAsJsonAsync(Project + "/connections", request, cancellationToken));

    internal WebApplicationFactory<Program> Instrument(
        ResourceTestObservations observations,
        Action<IServiceCollection>? configure = null) =>
        host.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<IInterceptor>(observations);
            services.AddSingleton<ILoggerProvider>(observations);
            configure?.Invoke(services);
        }));

    internal HttpClient CreateClient(
        string role = "platform-admin",
        WebApplicationFactory<Program>? instrumentedHost = null)
    {
        var client = (instrumentedHost ?? host).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens[role]);
        return client;
    }

    internal static async Task<ResourceTestFixture> StartAsync(
        PlatformTestPostgres postgres,
        CancellationToken cancellationToken)
    {
        var database = await postgres.CreateEmptyAsync(cancellationToken);
        var seed = new ControlTestDatabase(database);
        await seed.PrepareAsync(cancellationToken);
        var tokens = ControlTestDatabase.CreateRoleTokens();
        return new ResourceTestFixture(database, seed.OpenHost(tokens), tokens);
    }

    internal async Task<T> ReadAsync<T>(
        string sql,
        Guid id,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(database.Owner);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddWithValue("id", id);
        command.Parameters.AddWithValue("org", ControlTestDatabase.A1.OrganizationId);
        command.Parameters.AddWithValue("project", ControlTestDatabase.A1.ProjectId);
        return (T)(await command.ExecuteScalarAsync(cancellationToken))!;
    }

    internal static HttpConnectionDefinition Definition(int version = 1) => new()
    {
        ApiVersion = HttpConnectionDefinition.Version1,
        Name = "p4-erp",
        Kind = "http",
        Origin = Origin,
        Version = version,
        Authentication = new()
        {
            Type = "bearer",
            CredentialRef = "erp-runtime"
        },
        Operations =
        [
            new HttpOperationDefinition
            {
                Name = "p4.lookup",
                Version = 1,
                Method = "GET",
                PathTemplate = "/orders/{orderId}",
                RequiredPathParameters = ["orderId"],
                InputSchema = Input,
                OutputSchema = Output,
                ReadOnly = true,
                TimeoutSeconds = 5
            }
        ]
    };

    internal static TaskDefinition HttpTask(string reference) => new()
    {
        ApiVersion = TaskDefinition.Version1,
        Name = "p4.lookup",
        Kind = "http",
        Version = 1,
        InputSchema = Input,
        OutputSchema = Output,
        Spec = new()
        {
            ConnectionRef = reference,
            OperationRef = "p4.lookup@1",
            PathParameters = new()
            {
                ["orderId"] = "orderId"
            }
        }
    };

    internal static async Task AssertResponseAsync(
        Task<HttpResponseMessage> task,
        HttpStatusCode expected,
        string canary)
    {
        using var response = await task;
        Assert.Equal(expected, response.StatusCode);
        Assert.DoesNotContain(canary, await response.Content.ReadAsStringAsync());
    }

    public ValueTask DisposeAsync() => host.DisposeAsync();

    private static string Route(ProjectScope scope) =>
        $"/v1/organizations/{scope.OrganizationId}/projects/{scope.ProjectId}";
}
