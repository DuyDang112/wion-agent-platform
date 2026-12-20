using Microsoft.Extensions.DependencyInjection;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.MAF;

public static class MafRuntimeRegistration
{
    /// <summary>Registers the strict input-only/read-only runtime. The host must
    /// already register the real gateway, artifact store, keyed model policy,
    /// exact pin reader, validator and options in its activity scope.</summary>
    public static IServiceCollection AddWionAgentMafRuntime(this IServiceCollection services)
    {
        services.AddScoped<MafFunctionMiddleware>();
        services.AddScoped<MafGuardrails>();
        services.AddScoped<MafAgentFactory>();
        services.AddScoped<MafAgentTelemetryMiddleware>();
        services.AddScoped<MafAgentGuardrailMiddleware>();
        services.AddScoped<MafChatGuardrailMiddleware>();
        services.AddScoped<MafAgentPipeline>();
        services.AddScoped<MafChatPipeline>();
        services.AddScoped<IMafAgentInvoker, MafAgentInvoker>();
        services.AddScoped<IAgentRuntime, MafAgentRuntime>();
        services.AddScoped<IModelGateway, ModelGateway>();
        var hostLimit = ReadLimit("WION_MODEL_HOST_CONCURRENCY", 4);
        var projectLimit = ReadLimit("WION_MODEL_PROJECT_CONCURRENCY", hostLimit);
        services.AddSingleton<IExecutionCapacityLimiter>(_ => new LocalCapacityLimiter(hostLimit, projectLimit));
        return services;
    }

    private static int ReadLimit(string name, int fallback)
    {
        var value = Environment.GetEnvironmentVariable(name);
        return value is null ? fallback : int.TryParse(value, out var parsed) && parsed is >= 1 and <= 128
            ? parsed : throw new InvalidOperationException($"Invalid {name}.");
    }
}
