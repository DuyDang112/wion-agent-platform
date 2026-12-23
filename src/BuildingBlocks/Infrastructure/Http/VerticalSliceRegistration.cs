using System.Reflection;
using FluentValidation;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WionAgent.BuildingBlocks.Application;

namespace WionAgent.BuildingBlocks.Infrastructure;

public static class VerticalSliceRegistration
{
    public static IServiceCollection AddVerticalSlices(
        this IServiceCollection services,
        Assembly assembly)
    {
        foreach (var implementation in assembly.DefinedTypes.Where(type => type.IsClass && !type.IsAbstract))
        {
            if (implementation.IsAssignableTo(typeof(IApiEndpoint)))
            {
                services.TryAddEnumerable(ServiceDescriptor.Singleton(typeof(IApiEndpoint), implementation));
            }

            var handlers = implementation.ImplementedInterfaces.Where(contract =>
                contract.Assembly == assembly && contract.IsAssignableTo(typeof(IHandler)));
            foreach (var contract in handlers)
            {
                services.TryAddScoped(contract, implementation);
            }
        }

        services.AddValidatorsFromAssembly(assembly, ServiceLifetime.Scoped, includeInternalTypes: true);
        return services;
    }

    public static void MapVerticalSliceEndpoints(
        this IEndpointRouteBuilder routes,
        Func<IApiEndpoint, bool>? include = null)
    {
        foreach (var endpoint in routes.ServiceProvider.GetServices<IApiEndpoint>())
        {
            if (include is null || include(endpoint))
            {
                endpoint.MapEndpoint(routes);
            }
        }
    }
}
