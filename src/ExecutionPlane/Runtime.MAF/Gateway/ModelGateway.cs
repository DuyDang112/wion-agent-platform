using System.Security.Cryptography;
using System.Diagnostics;
using WionAgent.Runtime.Abstractions.Operations;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.MAF;

internal sealed class ModelGateway(
    IPinnedAgentExecutionReader pins,
    [FromKeyedServices("wionagent:model")] IExecutionPolicy policy,
    IModelCallStore calls, IModelCostPlanner prices,
    IExecutionCapacityLimiter capacity, IRunJsonArtifacts artifacts,
    IModelProviderClient provider, IAgentContextReader context, ILogger<ModelGateway> logger) : IModelGateway
{
    public async Task<Result<ModelResult>> InferAsync(ModelRequest request, CancellationToken ct)
    {
        using var span = ExecutionTelemetry.Traces.StartActivity("wionagent.model", ActivityKind.Internal);
        long start = Stopwatch.GetTimestamp();
        try
        {
            var result = await InferCoreAsync(request, ct);
            ExecutionTelemetry.Record(result.IsSuccess ? "model_ok" :
                result.Error!.Kind == ErrorKind.UnknownOutcome ? "model_unknown" : "model_rejected", start);
            if (!result.IsSuccess && result.Error!.Kind == ErrorKind.BudgetExceeded) ExecutionTelemetry.Record("budget_denied");
            return result;
        }
        catch
        {
            ExecutionTelemetry.Record("model_rejected", start);
            throw;
        }
    }

    private async Task<Result<ModelResult>> InferCoreAsync(ModelRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var scope = request.Scope;
        if (scope.InvocationId == Guid.Empty || scope.InvocationId != ExecutionIdentity.ForStep(scope.RunId, scope.StepKey)
            || request.Slot is < 0 or > 1 ||
            request.CallId != ExecutionIdentity.Call(scope, request.Slot) || request.Input.ArtifactId != ExecutionIdentity.ModelInput(scope, request.Slot)
            || scope.RunId != request.BudgetAccountId || request.MaxOutputTokens is < 1 or > 8192)
            return RuntimeErrors.Fail<ModelResult>("model_scope_denied", ErrorKind.Forbidden);

        var pinned = await pins.GetAsync(scope, ct);
        if (!pinned.IsSuccess) return Result<ModelResult>.Failure(pinned.Error!);
        var pin = pinned.Value;
        if (pin.Route.ModelVersionId != request.ModelVersionId || pin.Route.MaxOutputTokens != request.MaxOutputTokens || request.Slot == 1 && pin.Function is null)
            return RuntimeErrors.Fail<ModelResult>("model_pin_denied", ErrorKind.Forbidden);
        var allowed = await policy.CheckAsync(scope, request.ModelVersionId, false, ct);
        if (!allowed.IsSuccess) return Result<ModelResult>.Failure(allowed.Error!);

        // Independent validation, including the exact admitted tool output; no caller can
        // replace the task content or system prompt merely by having a valid run ID.
        var wire = await artifacts.ReadAsync(scope, request.Input, ct);
        if (!wire.IsSuccess) return Result<ModelResult>.Failure(wire.Error!);
        var decoded = ChatPayloadCodec.Decode(wire.Value);
        if (!decoded.IsSuccess) return Result<ModelResult>.Failure(decoded.Error!);
        var admitted = await artifacts.ReadAsync(scope, pin.Input, ct);
        if (!admitted.IsSuccess) return Result<ModelResult>.Failure(admitted.Error!);
        var snapshot = AgentContextSnapshot.Empty;
        if (pin.Profile is not null)
        {
            var inputAccess = AgentContentPolicy.Screen(admitted.Value);
            if (!inputAccess.IsSuccess) return Result<ModelResult>.Failure(inputAccess.Error!);
            var resolved = await context.ReadAsync(scope, request.Slot == 1, ct);
            if (!resolved.IsSuccess) return Result<ModelResult>.Failure(resolved.Error!);
            snapshot = resolved.Value;
            foreach (var item in snapshot.Items)
            {
                var screened = AgentContentPolicy.Screen(item.Json);
                if (!screened.IsSuccess) return Result<ModelResult>.Failure(screened.Error!);
            }
        }
        var canonical = MafPrompt.ForModel(pin, admitted.Value, snapshot, request.Slot);
        if (decoded.Value.System != canonical.System || decoded.Value.User != canonical.User)
            return RuntimeErrors.Fail<ModelResult>("model_payload_denied", ErrorKind.Forbidden);

        var fingerprint = Fingerprint(request, pin.Route.ManifestDigest);
        var prior = await calls.ReadAsync(scope, request.CallId, ct);
        if (!prior.IsSuccess) return Result<ModelResult>.Failure(prior.Error!);
        if (prior.Value is { } receipt)
        {
            ExecutionTelemetry.Record("model_replay");
            return Replay(receipt, fingerprint);
        }

        if (provider is IModelProviderPreflight preflight)
        {
            var available = await preflight.CheckAsync(scope, pin.Route, ct);
            if (!available.IsSuccess) return Result<ModelResult>.Failure(available.Error!);
        }
        var quote = await prices.QuoteAsync(request, pin.Route, ct);
        if (!quote.IsSuccess) return Result<ModelResult>.Failure(quote.Error!);
        var q = quote.Value;
        if (q.PriceVersionId == Guid.Empty || q.MaxInputTokens <= 0 || q.MaxOutputTokens != request.MaxOutputTokens
            || q.InputUsdPerToken < 0 || q.OutputUsdPerToken < 0 || q.MaximumUsd < 0
            || q.CachedInputUsdPerToken is < 0 || q.CachedInputUsdPerToken > q.InputUsdPerToken)
            return RuntimeErrors.Fail<ModelResult>("model_quote_invalid");
        var acquired = await capacity.AcquireAsync(scope, pin.Route.Provider, ct);
        if (!acquired.IsSuccess) return Result<ModelResult>.Failure(acquired.Error!);
        await using var lease = acquired.Value;

        allowed = await policy.CheckAsync(scope, request.ModelVersionId, false, ct);
        if (!allowed.IsSuccess) return Result<ModelResult>.Failure(allowed.Error!);
        var admission = await calls.ClaimAsync(request, fingerprint, q, ct);
        if (!admission.IsSuccess) return Result<ModelResult>.Failure(admission.Error!);
        return admission.Value switch
        {
            ExistingCall existing => Replay(existing.Receipt, fingerprint),
            SendGranted granted => await SendOnceAsync(request, granted.Permit, pin.Route, pin.Profile is not null, ct),
            _ => throw new InvalidOperationException("Unknown model admission.")
        };
    }

    private async Task<Result<ModelResult>> SendOnceAsync(ModelRequest request, ModelDispatchPermit permit, PinnedModelRoute route, bool advanced, CancellationToken ct)
    {
        bool entered = false, finalized = false;
        var abort = new Error("model_cancelled_before_send", "No provider dispatch.", ErrorKind.Unavailable);
        try
        {
            var allowed = await policy.CheckAsync(request.Scope, request.ModelVersionId, false, ct);
            if (!allowed.IsSuccess)
            {
                abort = allowed.Error!;
                return Result<ModelResult>.Failure(abort);
            }
            if (advanced)
            {
                var live = await context.ReadAsync(request.Scope, request.Slot == 1, ct);
                if (!live.IsSuccess)
                {
                    abort = live.Error!;
                    return Result<ModelResult>.Failure(abort);
                }
            }
            if (provider is IModelProviderPreflight preflight)
            {
                var ready = await preflight.CheckAsync(request.Scope, route, ct);
                if (!ready.IsSuccess)
                {
                    abort = ready.Error!;
                    return Result<ModelResult>.Failure(abort);
                }
            }
            ct.ThrowIfCancellationRequested();
            entered = true; // conservative ambiguity boundary, before calling the adapter.
            var sent = await provider.SendAsync(request, ct);
            if (!sent.IsSuccess) return RuntimeErrors.Fail<ModelResult>("model_outcome_unknown", ErrorKind.UnknownOutcome);

            var candidate = sent.Value;
            var actual = permit.Quote.Actual(candidate.Usage);
            var normalized = candidate with { Usage = candidate.Usage with { CostUsd = actual } };
            bool overBound = permit.Quote.ExceedsBounds(candidate.Usage) || actual > permit.Quote.MaximumUsd;
            Error? rejection = null;
            if (overBound)
                rejection = new("model_billing_bound_violated", "Accounting requires review.", ErrorKind.UnknownOutcome);
            else if (candidate.Output.ArtifactId != ExecutionIdentity.ModelOutput(request.Scope, request.Slot)
                || candidate.Output.MediaType != "application/json" || candidate.Output.SizeBytes is < 1 or > RuntimeBounds.MaxJsonBytes)
                rejection = new("model_output_invalid", "Candidate reference rejected.", ErrorKind.Validation);

            // Caller cancellation must not discard known billing. Independent bounded token.
            finalized = await PersistAsync(token => calls.CompleteAsync(permit, normalized, rejection, overBound, token));
            if (!finalized) return RuntimeErrors.Fail<ModelResult>("model_receipt_unknown", ErrorKind.UnknownOutcome);
            ct.ThrowIfCancellationRequested();
            return rejection is null ? Result<ModelResult>.Success(normalized) : Result<ModelResult>.Failure(rejection);
        }
        finally
        {
            if (!finalized)
            {
                // Includes provider exception/cancellation and lost DB commit acknowledgement.
                // MarkUnknown/Abort is fenced and never regresses a terminal receipt.
                _ = await PersistAsync(token => entered
                    ? calls.MarkUnknownAsync(permit, token)
                    : calls.AbortBeforeSendAsync(permit, abort, token));
            }
        }
    }

    private async Task<bool> PersistAsync(Func<CancellationToken, Task<Result<Unit>>> write)
    {
        using var accounting = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            var result = await write(accounting.Token);
            if (!result.IsSuccess) logger.LogWarning("Model accounting deferred: {Code}", result.Error!.Code);
            return result.IsSuccess;
        }
        catch (Exception error)
        {
            logger.LogWarning("Model accounting deferred: {ExceptionType}", error.GetType().Name);
            return false;
        }
    }

    private static Result<ModelResult> Replay(ModelCallReceipt receipt, string fingerprint)
    {
        if (receipt.Fingerprint != fingerprint)
            return RuntimeErrors.Fail<ModelResult>("model_call_conflict", ErrorKind.Conflict);
        return receipt.State switch
        {
            ModelCallState.Succeeded when receipt.Result is not null => Result<ModelResult>.Success(receipt.Result),
            ModelCallState.Failed when receipt.Failure is not null => Result<ModelResult>.Failure(receipt.Failure),
            _ => RuntimeErrors.Fail<ModelResult>("model_outcome_unknown", ErrorKind.UnknownOutcome)
        };
    }

    internal static string Fingerprint(ModelRequest r, string manifestDigest) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Version = 1,
            r.Scope.Project,
            r.Scope.RunId,
            r.Scope.DeploymentId,
            r.Scope.StepKey,
            r.Scope.InvocationId,
            r.CallId,
            r.ModelVersionId,
            r.BudgetAccountId,
            r.Input,
            r.MaxOutputTokens,
            ManifestDigest = manifestDigest
        })));
}
