using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Core;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Runtime.Models;
using WionAgent.Runtime.Tools;
using WionAgent.Workflow.Definitions;
using Xunit;

namespace WionAgent.Runtime.UnitTests.Architecture;

public sealed class GatewayRegistrationTests
{
    [Fact]
    public void StepPipelineUsesTheScopedPostgresPreparationAndJournal()
    {
        using var provider = Infrastructure().BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        var scope = first.ServiceProvider;
        var pipeline = scope.GetRequiredService<StepExecutionPipeline>();
        Assert.Same(pipeline, scope.GetRequiredService<StepExecutionPipeline>());
        Assert.NotSame(pipeline, second.ServiceProvider.GetRequiredService<StepExecutionPipeline>());
        Assert.Same(scope.GetRequiredService<DynamicStepPreparation>(), scope.GetRequiredService<IStepPreparation>());
        Assert.Same(scope.GetRequiredService<DynamicStepJournal>(), scope.GetRequiredService<IStepCompletion>());
    }

    [Fact]
    public void ModelGatewayRequiresScopedProviderAndSharesOnlyCapacity()
    {
        var services = Infrastructure().AddWionAgentModelRuntime();
        using (var missingProvider = services.BuildServiceProvider(validateScopes: true))
        using (var scope = missingProvider.CreateScope())
        {
            var error = Assert.Throws<InvalidOperationException>(() =>
                scope.ServiceProvider.GetRequiredService<IModelGateway>());
            Assert.Contains(nameof(IModelProvider), error.Message, StringComparison.Ordinal);
        }

        services.AddScoped<IModelProvider, UnusedProvider>();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        var gateway = Assert.IsType<ModelGateway>(first.ServiceProvider.GetRequiredService<IModelGateway>());
        Assert.Same(gateway, first.ServiceProvider.GetRequiredService<IModelGateway>());
        Assert.NotSame(gateway, second.ServiceProvider.GetRequiredService<IModelGateway>());
        Assert.NotSame(first.ServiceProvider.GetRequiredService<IModelProvider>(),
            second.ServiceProvider.GetRequiredService<IModelProvider>());
        var prices = Assert.IsType<PinnedModelCostPlanner>(first.ServiceProvider.GetRequiredService<IModelCostPlanner>());
        Assert.NotSame(prices, second.ServiceProvider.GetRequiredService<IModelCostPlanner>());
        Assert.Same(first.ServiceProvider.GetRequiredService<IExecutionCapacityLimiter>(),
            second.ServiceProvider.GetRequiredService<IExecutionCapacityLimiter>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConnectorCompositionScopesAuthorityAndExposesOnlyHostAdapters(bool includeMutation)
    {
        var services = Infrastructure().AddRegisteredConnectors(includeMutation);
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions
        {
            ValidateScopes = true,
            ValidateOnBuild = true
        });
        using var first = provider.CreateScope();
        using var second = provider.CreateScope();

        var gateway = Assert.IsType<ToolInvoker>(first.ServiceProvider.GetRequiredService<IToolInvoker>());
        Assert.Same(gateway, first.ServiceProvider.GetRequiredService<IToolInvoker>());
        Assert.NotSame(gateway, second.ServiceProvider.GetRequiredService<IToolInvoker>());
        Assert.Same(first.ServiceProvider.GetRequiredService<ToolCallAuthority>(),
            first.ServiceProvider.GetRequiredService<IToolDispatchAuthority>());
        Assert.Same(first.ServiceProvider.GetRequiredService<ToolCallStore>(),
            first.ServiceProvider.GetRequiredService<IToolCallStore>());
        Assert.NotSame(first.ServiceProvider.GetRequiredService<IToolCallStore>(),
            second.ServiceProvider.GetRequiredService<IToolCallStore>());
        Assert.IsType<RegisteredMcpToolAdapter>(
            first.ServiceProvider.GetRequiredKeyedService<IToolAdapter>(McpRegistry.Handler));
        Assert.Equal(includeMutation,
            first.ServiceProvider.GetKeyedService<IToolAdapter>("orders.record-review.v1") is not null);
        Assert.Equal(includeMutation,
            first.ServiceProvider.GetKeyedService<IToolAdapter>(TaskSpec.HttpHandler) is not null);
    }

    private static IServiceCollection Infrastructure()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddPostgreSqlExecutionStore(
            "Host=localhost;Database=unused;Ssl Mode=VerifyFull",
            "operator");
        services.Replace(ServiceDescriptor.Scoped(_ =>
            new ExecutionEnvironment(new(Guid.NewGuid(), Guid.NewGuid()), "operator", "test", "test")));
        services.Replace(ServiceDescriptor.Singleton(_ => new ArtifactCrypto(
            "test",
            new Dictionary<string, byte[]> { ["test"] = new byte[32] })));
        return services;
    }

    private sealed class UnusedProvider : IModelProvider
    {
        public Task<Result<Unit>> PrepareAsync(
            ExecutionScope scope,
            PinnedModelRoute route,
            CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<Result<Unit>> CheckBeforeSendAsync(
            ModelRequest request,
            PinnedModelRoute route,
            ModelDispatchPermit permit,
            CancellationToken ct) =>
            throw new NotSupportedException();

        public Task<Result<ModelResult>> SendAsync(
            ModelRequest request,
            ModelDispatchPermit permit,
            CancellationToken ct) =>
            throw new NotSupportedException();
    }
}
