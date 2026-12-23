using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Models;

internal sealed class ModelDispatch(
    [FromKeyedServices("wionagent:model")] IExecutionPolicy policy,
    IAgentContextReader context,
    IModelProvider provider,
    IModelCallStore calls,
    ILogger<ModelDispatch> logger)
{
    internal async Task<Result<ModelResult>> SendOnceAsync(
        ModelRequest request,
        ModelDispatchPermit permit,
        PinnedAgentExecution pin,
        CancellationToken ct)
    {
        bool entered = false;
        bool finalized = false;
        var abort = new Error("model_cancelled_before_send", "No provider dispatch.", ErrorKind.Unavailable);
        try
        {
            var ready = await CheckBeforeSendAsync(request, permit, pin, ct);
            if (!ready.IsSuccess)
            {
                abort = ready.Error!;
                return Result<ModelResult>.Failure(abort);
            }

            ct.ThrowIfCancellationRequested();
            entered = true;
            var sent = await provider.SendAsync(request, permit, ct);
            if (!sent.IsSuccess)
            {
                return RuntimeErrors.Fail<ModelResult>("model_outcome_unknown", ErrorKind.UnknownOutcome);
            }

            var (normalized, rejection, overBound) = VerifyCandidate(request, permit.Quote, sent.Value);
            // Caller cancellation must not discard known billing.
            finalized = await PersistAsync(token => calls.CompleteAsync(permit, normalized, rejection, overBound, token));
            if (!finalized)
            {
                return RuntimeErrors.Fail<ModelResult>("model_receipt_unknown", ErrorKind.UnknownOutcome);
            }

            ct.ThrowIfCancellationRequested();
            return rejection is null ? Result<ModelResult>.Success(normalized) : Result<ModelResult>.Failure(rejection);
        }
        finally
        {
            if (!finalized)
            {
                // Includes provider interruption and lost commit acknowledgement. Both writes are fenced.
                _ = await PersistAsync(token => entered
                    ? calls.MarkUnknownAsync(permit, token)
                    : calls.AbortBeforeSendAsync(permit, abort, token));
            }
        }
    }

    private async Task<Result<Unit>> CheckBeforeSendAsync(
        ModelRequest request,
        ModelDispatchPermit permit,
        PinnedAgentExecution pin,
        CancellationToken ct)
    {
        var allowed = await policy.CheckAsync(request.Scope, request.ModelVersionId, false, ct);
        if (!allowed.IsSuccess)
        {
            return allowed;
        }

        if (pin.Profile is not null)
        {
            var live = await context.ReadAsync(request.Scope, request.Slot == 1, ct);
            if (!live.IsSuccess)
            {
                return Result<Unit>.Failure(live.Error!);
            }
        }

        return await provider.CheckBeforeSendAsync(request, pin.Route, permit, ct);
    }

    private static (ModelResult Result, Error? Rejection, bool OverBound) VerifyCandidate(
        ModelRequest request,
        ModelCostQuote quote,
        ModelResult candidate)
    {
        var actual = quote.Actual(candidate.Usage);
        var normalized = candidate with { Usage = candidate.Usage with { CostUsd = actual } };
        bool overBound = quote.ExceedsBounds(candidate.Usage) || actual > quote.MaximumUsd;
        Error? rejection = null;
        if (overBound)
        {
            rejection = new("model_billing_bound_violated", "Accounting requires review.", ErrorKind.UnknownOutcome);
        }
        else if (candidate.Output.ArtifactId != ExecutionIdentity.ModelOutput(request.Scope, request.Slot)
            || candidate.Output.MediaType != "application/json"
            || candidate.Output.SizeBytes is < 1 or > RuntimeBounds.MaxJsonBytes)
        {
            rejection = new("model_output_invalid", "Candidate reference rejected.", ErrorKind.Validation);
        }

        return (normalized, rejection, overBound);
    }

    private async Task<bool> PersistAsync(Func<CancellationToken, Task<Result<Unit>>> write)
    {
        using var accounting = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            var result = await write(accounting.Token);
            if (!result.IsSuccess)
            {
                logger.LogWarning("Model accounting deferred: {Code}", result.Error!.Code);
            }

            return result.IsSuccess;
        }
        catch (Exception error)
        {
            logger.LogWarning("Model accounting deferred: {ExceptionType}", error.GetType().Name);
            return false;
        }
    }
}
