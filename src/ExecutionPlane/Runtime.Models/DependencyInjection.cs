using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Models;

public static class ModelRuntimeRegistration
{
    public static IServiceCollection AddWionAgentModelRuntime(this IServiceCollection services)
    {
        services.AddScoped<IModelGateway, ModelGateway>();
        services.AddScoped<ModelDispatch>();
        services.AddScoped<ModelInputValidation>();
        services.TryAddScoped<IModelCostPlanner, PinnedModelCostPlanner>();
        var hostLimit = ReadLimit("WION_MODEL_HOST_CONCURRENCY", 4);
        var projectLimit = ReadLimit("WION_MODEL_PROJECT_CONCURRENCY", hostLimit);
        services.AddSingleton<IExecutionCapacityLimiter>(_ => new LocalCapacityLimiter(hostLimit, projectLimit));
        return services;
    }

    private static int ReadLimit(
        string name,
        int fallback)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return value is null ? fallback : int.TryParse(value, out var parsed) && parsed is >= 1 and <= 128
            ? parsed : throw new InvalidOperationException($"Invalid {name}.");
    }
}
