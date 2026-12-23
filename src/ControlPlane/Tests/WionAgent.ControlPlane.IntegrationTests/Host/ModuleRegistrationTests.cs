using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using WionAgent.BuildingBlocks.Infrastructure;
using WionAgent.ControlPlane.Definitions.Features;
using WionAgent.ControlPlane.Deployment.Features;
using WionAgent.ControlPlane.Governance.Features;
using WionAgent.ControlPlane.Resources.Features;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.PostgreSql.Reads;
using Xunit;

namespace WionAgent.ControlPlane.Tests.Host;

public sealed class ModuleRegistrationTests
{
    [Fact]
    [Trait("Environment", "InProcess")]
    public async Task AddModules_RepeatedScan_RegistersEachServiceOnce()
    {
        var services = new ServiceCollection();
        for (var scan = 0; scan < 2; scan++)
        {
            services.AddDefinitionsModule(_ =>
                throw new InvalidOperationException("This test never opens a database."));
            services.AddResourcesModule(
                _ => throw new InvalidOperationException("This test never opens a database."),
                _ => throw new InvalidOperationException("This test has no verified scope."));
            services.AddGovernanceModule(
                _ => throw new InvalidOperationException("This test never opens a database."),
                _ => throw new InvalidOperationException("This test has no verified scope."));
            services.AddDeploymentModule(_ =>
                throw new InvalidOperationException("This test never opens a database."));
            services.AddVerticalSlices(typeof(ProbeValidator).Assembly);
        }

        var handler = Assert.Single(services, descriptor => descriptor.ServiceType.Name == "IGetAgentDraftHandler");
        Assert.Equal(ServiceLifetime.Scoped, handler.Lifetime);
        Assert.True(handler.ImplementationType!.IsNotPublic);
        var publication = Assert.Single(services, descriptor => descriptor.ServiceType.Name == "IPublishDraftHandler");
        Assert.Equal(ServiceLifetime.Scoped, publication.Lifetime);
        Assert.True(publication.ImplementationType!.IsNotPublic);
        Assert.Equal(ServiceLifetime.Scoped,
            Assert.Single(services, descriptor => descriptor.ServiceType == typeof(ControlReadDbContext)).Lifetime);
        var endpoint = Assert.Single(services, descriptor =>
            descriptor.ServiceType == typeof(IApiEndpoint) &&
            descriptor.ImplementationType == typeof(GetAgentDraftEndpoint));
        Assert.Equal(typeof(GetAgentDraftEndpoint), endpoint.ImplementationType);
        Assert.Equal(ServiceLifetime.Singleton, endpoint.Lifetime);
        Assert.Equal(ServiceLifetime.Scoped,
            Assert.Single(services, descriptor => descriptor.ServiceType == typeof(IValidator<ProbeRequest>)).Lifetime);

        await using var root = services.BuildServiceProvider(validateScopes: true);
        await using var first = root.CreateAsyncScope();
        await using var second = root.CreateAsyncScope();
        var validator = Assert.Single(first.ServiceProvider.GetServices<IValidator<ProbeRequest>>());
        Assert.IsType<ProbeValidator>(validator);
        Assert.Same(validator, first.ServiceProvider.GetRequiredService<IValidator<ProbeRequest>>());
        Assert.NotSame(validator, second.ServiceProvider.GetRequiredService<IValidator<ProbeRequest>>());
        Assert.False((await validator.ValidateAsync(new ProbeRequest(""))).IsValid);
    }

    internal sealed record ProbeRequest(string Value);

    internal sealed class ProbeValidator : AbstractValidator<ProbeRequest>
    {
        public ProbeValidator()
        {
            RuleFor(request => request.Value).NotEmpty();
        }
    }
}
