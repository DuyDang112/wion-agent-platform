using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Reflection;
using System.Text.RegularExpressions;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.Tests;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Host;

[Collection(ControlPostgresCollection.Name)]
public sealed class RouteInventoryTests(PlatformTestPostgres postgres)
{
    private const string Org = "/v1/organizations/{org:guid}";

    private const string Project = Org + "/projects/{project:guid}";

    private static readonly string[] RetiredRoutes =
    [
        "GET " + Project + "/governance/credentials/openai",
        "PUT " + Project + "/governance/credentials/openai",
        "GET " + Project + "/model-versions"
    ];

    private static readonly MatrixRoute[] HttpConnectionReadRoutes =
    [
        new("GET " + Project + "/connections/{id:guid}/versions", "Resources", "read"),
        new("GET " + Project + "/connections/{id:guid}/versions/{version:guid}/operations", "Resources", "read")
    ];

    [ControlPostgresFact]
    [Trait("Environment", "Testcontainers")]
    public async Task MapEndpoints_AllRoutes_MatchApprovedInventory()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        var database = await postgres.CreateEmptyAsync(deadline.Token);
        var seed = new ControlTestDatabase(database);
        await seed.PrepareAsync(deadline.Token);
        await using var host = seed.OpenHost(ControlTestDatabase.CreateRoleTokens());
        using var client = host.CreateClient();
        var endpoints = host.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .SelectMany(endpoint => endpoint.Metadata.GetRequiredMetadata<HttpMethodMetadata>().HttpMethods
                .Select(method => (Key: Key(method, endpoint.RoutePattern.RawText!), Endpoint: endpoint)))
            .ToDictionary(route => route.Key, route => route.Endpoint);

        var baseline = ReadMatrix()
            .Where(route => !RetiredRoutes.Contains(route.Key))
            .Concat(HttpConnectionReadRoutes)
            .ToArray();
        Assert.Equal(112, baseline.Length);
        var businessKeys = endpoints.Keys.Where(key => key.Contains(" /v1/", StringComparison.Ordinal));
        Assert.Equal(
            baseline.Select(route => route.Key).Order(StringComparer.Ordinal),
            businessKeys.Order(StringComparer.Ordinal));
        foreach (var route in baseline)
        {
            var metadata = endpoints[route.Key].Metadata;
            var assembly = metadata.GetRequiredMetadata<MethodInfo>().DeclaringType!.Assembly.GetName().Name;
            Assert.Equal($"WionAgent.ControlPlane.{route.Module}.Features", assembly);
            var policies = metadata.GetOrderedMetadata<IAuthorizeData>();
            Assert.Contains(policies, policy => string.IsNullOrEmpty(policy.Policy));
            Assert.Null(metadata.GetMetadata<IAllowAnonymous>());
            if (route.Policy is "read" or "edit" or "publish" or "operate" or "org-admin" or "project-admin")
            {
                Assert.Contains(policies, policy => policy.Policy == route.Policy);
            }

            await AssertAuthenticationAsync(client, route.Key, deadline.Token);
        }

        await AssertHostRoutesAsync(client);
    }

    private static async Task AssertAuthenticationAsync(
        HttpClient client,
        string route,
        CancellationToken cancellationToken)
    {
        var parts = route.Split(' ', 2);
        var path = Regex.Replace(parts[1], @"\{[^}]+\}", ControlTestDatabase.A1.ProjectId.ToString());
        using var request = new HttpRequestMessage(new HttpMethod(parts[0]), path);
        using var response = await client.SendAsync(request, cancellationToken);
        Assert.True(response.StatusCode == HttpStatusCode.Unauthorized, $"{route}: {response.StatusCode}");
    }

    private static async Task AssertHostRoutesAsync(HttpClient client)
    {
        Assert.Equal("ok", (await Body(client.GetAsync("/healthz"))).GetProperty("status").GetString());
        Assert.Equal("ready", (await Body(client.GetAsync("/readyz"))).GetProperty("status").GetString());
        await Status(client.GetAsync("/metrics"), HttpStatusCode.NotFound);
        await Status(client.GetAsync("/swagger/index.html"), HttpStatusCode.OK);
        var swagger = await Body(client.GetAsync("/swagger/v1/swagger.json"));
        Assert.Equal("v1", swagger.GetProperty("info").GetProperty("version").GetString());
        Assert.Equal(95, swagger.GetProperty("paths").EnumerateObject().Count());
        var schemas = swagger.GetProperty("components").GetProperty("schemas");
        Assert.DoesNotContain(schemas.EnumerateObject(), schema =>
            schema.Name.StartsWith("WionAgent.ControlPlane.Api.", StringComparison.Ordinal));
    }

    private static MatrixRoute[] ReadMatrix()
    {
        var path = Path.Combine(
            PlatformTestPostgres.Root,
            "docs/refactoring/WIONAGENT-CONTROL-PLANE-PHASE-0.md");
        var routes = new List<MatrixRoute>();
        foreach (var line in File.ReadLines(path))
        {
            if (!line.StartsWith("| ", StringComparison.Ordinal) ||
                !line.Contains(" → ", StringComparison.Ordinal))
            {
                continue;
            }

            var columns = line.Split('|', StringSplitOptions.TrimEntries);
            var route = columns[1].Split(' ', 2);
            if (route.Length != 2 || route[1][0] is not ('P' or 'O' or 'V'))
            {
                continue;
            }

            var prefix = route[1][0] switch
            {
                'P' => Project,
                'O' => Org,
                _ => "/v1"
            };
            var suffix = route[1][1..];
            var owner = columns[2].Split(" → ")[1].Split('/')[0];
            routes.Add(new MatrixRoute(
                Key(route[0], prefix + suffix),
                owner,
                columns[3]));
        }

        return routes.ToArray();
    }

    private static string Key(
        string method,
        string path) => $"{method.ToUpperInvariant()} {path.TrimEnd('/')}";

    private sealed record MatrixRoute(
        string Key,
        string Module,
        string Policy);
}
