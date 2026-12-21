using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.MAF;

namespace WionAgent.Execution.Agent.Worker;

/// <summary>Activity-scoped authorization. A provider cannot substitute a route or use a different org's key.</summary>
public sealed class ProviderRouter(MockModelProvider mock, OpenAiChatProvider openai, OpenAiProviderOptions options,
    AdditionalChatProvider additional, OrganizationProviderCredentials credentials, NpgsqlDataSource db)
    : IModelProviderClient, IModelProviderPreflight
{
    private string? key;
    private ExecutionScope? bound;
    private PinnedModelRoute? pinned;

    public async Task<Result<Unit>> CheckAsync(ExecutionScope scope, PinnedModelRoute route, CancellationToken ct)
    {
        key = null;
        bound = null;
        pinned = null;
        if (!await ModelRegistry.EnabledAsync(db, scope.Project, route.ModelVersionId, ct)) return Denied();
        if (route.Provider == "mock" && route.Model != DefaultExecutionProfile.ModelName ||
            route.Provider == "openai" && !options.Enabled ||
            route.Provider == "anthropic" && Environment.GetEnvironmentVariable("WION_ENABLE_ANTHROPIC") != "true" ||
            route.Provider == "local" && AdditionalChatProvider.LocalEndpoint() is null ||
            !OrganizationProviderCredentials.Supported(route.Provider)) return Denied();
        var resolved = await credentials.ReadAsync(scope.Project, route.Provider, ct);
        if (!resolved.Enabled) return Denied();
        key = resolved.ApiKey;
        bound = scope;
        pinned = route;
        return Result<Unit>.Success(default);
    }

    public async Task<Result<ModelResult>> SendAsync(ModelRequest request, CancellationToken ct)
    {
        var route = pinned;
        if (bound != request.Scope || route is null || route.ModelVersionId != request.ModelVersionId ||
            route.MaxOutputTokens != request.MaxOutputTokens)
            return RuntimeErrors.Fail<ModelResult>("provider_pin_denied", ErrorKind.Forbidden);
        var secret = key;
        bound = null;
        pinned = null;
        key = null;
        return route.Provider switch
        {
            "mock" => await mock.SendAsync(request, ct),
            "openai" => await openai.SendWithKeyAsync(request, secret, ct, route.Model),
            "anthropic" or "local" when secret is not null => await additional.SendAsync(request, route, secret, ct),
            _ => RuntimeErrors.Fail<ModelResult>("provider_not_enabled", ErrorKind.Forbidden)
        };
    }

    private static Result<Unit> Denied() => RuntimeErrors.Fail<Unit>("provider_not_enabled", ErrorKind.Forbidden);
}
