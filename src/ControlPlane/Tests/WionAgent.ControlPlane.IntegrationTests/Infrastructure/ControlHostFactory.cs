using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using System.Security.Cryptography;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Tenancy;
using WionAgent.Persistence.Tests;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Tests.Infrastructure;

internal sealed class ControlHostFactory(
    PlatformTestDatabase database,
    IReadOnlyDictionary<string, string> roleTokens,
    string operatorToken) : WebApplicationFactory<Program>
{
    protected override IHost CreateHost(IHostBuilder builder)
    {
        var settings = new Dictionary<string, string?>
        {
            ["WION_AUTH_MODE"] = "local",
            ["WION_CONTROL_CONNECTION"] = database.Control,
            ["WION_SWAGGER_ENABLED"] = "true"
        };
        foreach (var (role, token) in roleTokens)
        {
            settings[$"WION_API_{role.Replace('-', '_').ToUpperInvariant()}_TOKEN"] = token;
        }

        builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(settings));
        return base.CreateHost(builder);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureLogging(logging => logging.ClearProviders());
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<NpgsqlDataSource>();
            services.AddSingleton(_ => ScopedPostgresConnection.CreateDataSource(database.Runtime));
            services.RemoveAll<ExecutionHostIdentity>();
            services.AddSingleton(_ => new ExecutionHostIdentity(
                new ExecutionEnvironment(
                    new ProjectScope(Guid.Empty, Guid.Empty),
                    "operator",
                    "control-p1",
                    operatorToken)));
            services.RemoveAll<ArtifactCrypto>();
            services.AddSingleton(_ => new ArtifactCrypto("control-p1-artifact",
                new Dictionary<string, byte[]> { ["control-p1-artifact"] = RandomNumberGenerator.GetBytes(32) }));
            services.RemoveAll<ProviderCredentialVault>();
            services.AddSingleton(_ => new ProviderCredentialVault(
                Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
                "control-p1"));
        });
    }
}
