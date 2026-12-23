using Microsoft.Extensions.DependencyInjection;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.MAF;

public static class MafRuntimeRegistration
{
    /// <summary>
    /// Registers the MAF agent runtime in the activity scope.
    /// </summary>
    /// <remarks>
    /// The host provides the metered model gateway, governed tool invoker, and other activity-scoped dependencies.
    /// </remarks>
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
        services.AddScoped<IAgentRuntime, MafAgentRuntime>();
        return services;
    }
}
