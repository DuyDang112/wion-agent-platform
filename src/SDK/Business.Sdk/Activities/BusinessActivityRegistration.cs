using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Business.Sdk;

public interface IRegisteredBusinessActivity
{
    CapabilityDefinition Definition { get; }
    Task<Result<string>> ExecuteAsync(BusinessActivityContext context, string json, CancellationToken ct);
}

public static class BusinessActivityRegistration
{
    public static IServiceCollection AddBusinessActivity<THandler, TInput, TOutput>(
        this IServiceCollection services, CapabilityDefinition descriptor)
        where THandler : class, IBusinessActivity<TInput, TOutput>
    {
        if (descriptor.Kind != "activity" || !descriptor.ReadOnly || descriptor.HandlerKey is null)
            throw new ArgumentException("Only registered read-only activities are supported.");
        services.AddScoped<THandler>();
        services.AddKeyedScoped<IRegisteredBusinessActivity>(descriptor.HandlerKey,
            (sp, _) => new Adapter<TInput, TOutput>(descriptor, sp.GetRequiredService<THandler>()));
        return services;
    }

    private sealed class Adapter<TInput, TOutput>(
        CapabilityDefinition definition, IBusinessActivity<TInput, TOutput> handler)
        : IRegisteredBusinessActivity
    {
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
        {
            UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
            MaxDepth = 16
        };

        public CapabilityDefinition Definition => definition;

        public async Task<Result<string>> ExecuteAsync(
            BusinessActivityContext context, string json, CancellationToken ct)
        {
            TInput? input;
            try { input = JsonSerializer.Deserialize<TInput>(json, Json); }
            catch (JsonException) { return RuntimeErrors.Fail<string>("activity_input_invalid"); }
            if (input is null) return RuntimeErrors.Fail<string>("activity_input_missing");
            var result = await handler.ExecuteAsync(context, input, ct);
            return result.IsSuccess
                ? Result<string>.Success(JsonSerializer.Serialize(result.Value, Json))
                : Result<string>.Failure(result.Error!);
        }
    }
}
