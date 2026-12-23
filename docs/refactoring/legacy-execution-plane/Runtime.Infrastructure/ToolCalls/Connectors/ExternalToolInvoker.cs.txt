using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Infrastructure;

public sealed record HttpToolDispatch(string Fingerprint, long ConnectionRevision, int TimeoutSeconds,
    Func<string, string?, CancellationToken, Task<string>> Send);

/// <summary>One external dispatch permit, bounded transport, atomic confirmation. Fail closed on ambiguity.</summary>
public sealed class ExternalToolInvoker(ConnectorRoute route, ConnectorTransport transport, McpConnector mcp,
    ToolCallStore calls, IRunJsonArtifacts artifacts, string? bearer = null, bool useLegacyToken = true,
    Func<CancellationToken, Task<string?>>? acquireBearer = null, Func<CancellationToken, Task<bool>>? authorizeSend = null,
    McpDiscoveredTool? expectedTool = null, long mcpRevision = 0, HttpToolDispatch? httpTask = null) : IToolInvoker
{
    public async Task<Result<ToolResult>> InvokeAsync(ToolRequest request, CancellationToken ct)
    {
        if (request.SideEffectsDisabled == route.Mutation)
            return RuntimeErrors.Fail<ToolResult>("connector_mode_denied", ErrorKind.Forbidden);
        bool allowNewDispatch = route.Endpoint is not null &&
            (!route.Mutation || Environment.GetEnvironmentVariable("WION_ENABLE_MUTATIONS") == "true");
        var input = await artifacts.ReadAsync(request.Scope, request.Input, ct);
        if (!input.IsSuccess) return Result<ToolResult>.Failure(input.Error!);
        var claim = await calls.ClaimAsync(request, route.Handler, route.Mutation, allowNewDispatch, ct,
            httpTask?.Fingerprint, httpTask?.ConnectionRevision ?? 0);
        if (!claim.IsSuccess) return Result<ToolResult>.Failure(claim.Error!);
        if (!claim.Value.MayDispatch)
            return claim.Value.Output is { } previous ? Confirmed(previous) : Unknown();
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(httpTask?.TimeoutSeconds ?? 10));
            await EnsureAuthorizedAsync(timeout.Token);
            var accessToken = acquireBearer is null ? bearer : await acquireBearer(timeout.Token);
            if (acquireBearer is not null && accessToken is null) throw new InvalidDataException("Token acquisition failed.");
            await EnsureAuthorizedAsync(timeout.Token);
            var key = ToolCallStore.ActionKey(request.Scope);
            var output = httpTask is not null ? await httpTask.Send(key, accessToken, timeout.Token) : route.McpTool is { } name
                ? await mcp.CallAsync(route.Endpoint!, name, input.Value, key, timeout.Token, accessToken, useLegacyToken, authorizeSend, expectedTool)
                : (await transport.PostAsync(route.Endpoint!, input.Value, key, false, null, false, false, timeout.Token)).Json;
            var confirmed = await calls.ConfirmAsync(request, output, timeout.Token, mcpRevision, httpTask?.ConnectionRevision ?? 0);
            if (confirmed.IsSuccess) return Confirmed(confirmed.Value);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidDataException or
            System.Text.Json.JsonException or InvalidOperationException or KeyNotFoundException or Npgsql.NpgsqlException or System.Text.DecoderFallbackException)
        {
            // Once the permit committed, never infer that no side effect occurred from a transport error.
        }
        using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try { await calls.MarkUnknownAsync(request.Scope, cleanup.Token); }
        catch (Exception ex) when (ex is Npgsql.NpgsqlException or OperationCanceledException) { /* dispatching is unknown too */ }
        ct.ThrowIfCancellationRequested();
        return Unknown();
    }

    private async Task EnsureAuthorizedAsync(CancellationToken ct)
    {
        if (authorizeSend is not null && !await authorizeSend(ct)) throw new InvalidDataException("Connector access changed.");
    }

    private static Result<ToolResult> Confirmed(ArtifactReference output) =>
        Result<ToolResult>.Success(new(output, ActionState.Confirmed, null, null));
    private static Result<ToolResult> Unknown() =>
        Result<ToolResult>.Success(new(null, ActionState.Unknown, null, "tool_outcome_unknown"));
}
