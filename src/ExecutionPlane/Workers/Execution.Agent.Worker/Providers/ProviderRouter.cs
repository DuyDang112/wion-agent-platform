using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Models;

namespace WionAgent.Execution.Agent.Worker;

/// <summary>
/// Resolves live provider credentials for the exact pinned route in the activity scope.
/// </summary>
public sealed class ProviderRouter(
    MockModelProvider mock,
    OpenAiChatProvider openai,
    OpenAiProviderOptions options,
    AdditionalChatProvider additional,
    OrganizationProviderCredentials credentials,
    NpgsqlDataSource db) : IModelProvider
{
    private PreparedDispatch? _dispatch;

    public async Task<Result<Unit>> PrepareAsync(
        ExecutionScope scope,
        PinnedModelRoute route,
        CancellationToken ct)
    {
        _dispatch = null;
        var credential = await ReadCredentialAsync(scope, route, ct);
        return credential.Enabled ? Result<Unit>.Success(default) : Denied();
    }

    public async Task<Result<Unit>> CheckBeforeSendAsync(
        ModelRequest request,
        PinnedModelRoute route,
        ModelDispatchPermit permit,
        CancellationToken ct)
    {
        _dispatch = null;
        if (permit.Scope != request.Scope || permit.CallId != request.CallId || permit.Fence == Guid.Empty ||
            request.ModelVersionId != route.ModelVersionId || request.MaxOutputTokens != route.MaxOutputTokens ||
            permit.Quote.PriceVersionId != route.PriceVersionId || permit.Quote.MaxOutputTokens != route.MaxOutputTokens)
        {
            return RuntimeErrors.Fail<Unit>("provider_pin_denied", ErrorKind.Forbidden);
        }

        var credential = await ReadCredentialAsync(request.Scope, route, ct);
        if (!credential.Enabled)
        {
            return Denied();
        }

        _dispatch = new(request, route, permit, credential);
        return Result<Unit>.Success(default);
    }

    public async Task<Result<ModelResult>> SendAsync(
        ModelRequest request,
        ModelDispatchPermit permit,
        CancellationToken ct)
    {
        var dispatch = _dispatch;
        _dispatch = null;
        if (dispatch is null || dispatch.Request != request || !ReferenceEquals(dispatch.Permit, permit))
        {
            return RuntimeErrors.Fail<ModelResult>("provider_pin_denied", ErrorKind.Forbidden);
        }

        var route = dispatch.Route;
        var secret = dispatch.Credential.ApiKey;
        return route.Provider switch
        {
            "mock" => await mock.SendAsync(request, ct),
            "openai" => await openai.SendWithKeyAsync(request, secret, ct, route.Model),
            "anthropic" or "local" when secret is not null => await additional.SendAsync(request, route, secret, ct),
            _ => RuntimeErrors.Fail<ModelResult>("provider_not_enabled", ErrorKind.Forbidden)
        };
    }

    private async Task<OrganizationProviderCredential> ReadCredentialAsync(
        ExecutionScope scope,
        PinnedModelRoute route,
        CancellationToken ct)
    {
        if (!await ModelRegistry.EnabledAsync(db, scope.Project, route.ModelVersionId, ct) ||
            route.Provider == "mock" && route.Model != ModelAdapterDefaults.MockModelName ||
            route.Provider == "openai" && !options.Enabled ||
            route.Provider == "anthropic" && Environment.GetEnvironmentVariable("WION_ENABLE_ANTHROPIC") != "true" ||
            route.Provider == "local" && AdditionalChatProvider.LocalEndpoint() is null ||
            !OrganizationProviderCredentials.Supported(route.Provider))
        {
            return new(false, null);
        }

        return await credentials.ReadAsync(scope.Project, route.Provider, ct);
    }

    private static Result<Unit> Denied() =>
        RuntimeErrors.Fail<Unit>("provider_not_enabled", ErrorKind.Forbidden);

    private sealed record PreparedDispatch(
        ModelRequest Request,
        PinnedModelRoute Route,
        ModelDispatchPermit Permit,
        OrganizationProviderCredential Credential);
}
