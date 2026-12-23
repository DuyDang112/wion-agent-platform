using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Operations;

namespace WionAgent.Runtime.Models;

internal sealed class ModelGateway(
    IPinnedAgentExecutionReader pins,
    [FromKeyedServices("wionagent:model")] IExecutionPolicy policy,
    IModelCallStore calls,
    IModelCostPlanner prices,
    IExecutionCapacityLimiter capacity,
    IModelProvider provider,
    ModelInputValidation input,
    ModelDispatch dispatch) : IModelGateway
{
    public async Task<Result<ModelResult>> InferAsync(
        ModelRequest request,
        CancellationToken ct)
    {
        using var span = ExecutionTelemetry.Traces.StartActivity("wionagent.model", ActivityKind.Internal);
        long start = Stopwatch.GetTimestamp();
        try
        {
            var result = await InferCoreAsync(request, ct);
            ExecutionTelemetry.Record(result.IsSuccess ? "model_ok" :
                result.Error!.Kind == ErrorKind.UnknownOutcome ? "model_unknown" : "model_rejected", start);
            if (!result.IsSuccess && result.Error!.Kind == ErrorKind.BudgetExceeded)
            {
                ExecutionTelemetry.Record("budget_denied");
            }

            return result;
        }
        catch
        {
            ExecutionTelemetry.Record("model_rejected", start);
            throw;
        }
    }

    private async Task<Result<ModelResult>> InferCoreAsync(
        ModelRequest request,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var scope = request.Scope;
        if (scope.InvocationId == Guid.Empty || scope.InvocationId != ExecutionIdentity.ForStep(scope.RunId, scope.StepKey)
            || request.Slot is < 0 or > 1 || request.CallId != ExecutionIdentity.Call(scope, request.Slot)
            || request.Input.ArtifactId != ExecutionIdentity.ModelInput(scope, request.Slot)
            || scope.RunId != request.BudgetAccountId || request.MaxOutputTokens is < 1 or > 8192)
        {
            return RuntimeErrors.Fail<ModelResult>("model_scope_denied", ErrorKind.Forbidden);
        }

        var pinned = await pins.GetAsync(scope, ct);
        if (!pinned.IsSuccess)
        {
            return Result<ModelResult>.Failure(pinned.Error!);
        }

        var pin = pinned.Value;
        if (pin.Route.ModelVersionId != request.ModelVersionId || pin.Route.MaxOutputTokens != request.MaxOutputTokens
            || request.Slot == 1 && pin.Function is null)
        {
            return RuntimeErrors.Fail<ModelResult>("model_pin_denied", ErrorKind.Forbidden);
        }

        var allowed = await policy.CheckAsync(scope, request.ModelVersionId, false, ct);
        if (!allowed.IsSuccess)
        {
            return Result<ModelResult>.Failure(allowed.Error!);
        }

        var validated = await input.ValidateAsync(request, pin, ct);
        if (!validated.IsSuccess)
        {
            return Result<ModelResult>.Failure(validated.Error!);
        }

        var fingerprint = Fingerprint(request, pin.Route.ManifestDigest);
        var prior = await calls.ReadAsync(scope, request.CallId, ct);
        if (!prior.IsSuccess)
        {
            return Result<ModelResult>.Failure(prior.Error!);
        }

        if (prior.Value is { } receipt)
        {
            ExecutionTelemetry.Record("model_replay");
            return Replay(receipt, fingerprint);
        }

        return await ClaimAndDispatchAsync(request, pin, fingerprint, ct);
    }

    private async Task<Result<ModelResult>> ClaimAndDispatchAsync(
        ModelRequest request,
        PinnedAgentExecution pin,
        string fingerprint,
        CancellationToken ct)
    {
        var available = await provider.PrepareAsync(request.Scope, pin.Route, ct);
        if (!available.IsSuccess)
        {
            return Result<ModelResult>.Failure(available.Error!);
        }

        var quoted = await prices.QuoteAsync(request, pin.Route, ct);
        if (!quoted.IsSuccess)
        {
            return Result<ModelResult>.Failure(quoted.Error!);
        }

        var quote = quoted.Value;
        if (quote.PriceVersionId == Guid.Empty || quote.MaxInputTokens <= 0
            || quote.MaxOutputTokens != request.MaxOutputTokens
            || quote.InputUsdPerToken < 0 || quote.OutputUsdPerToken < 0 || quote.MaximumUsd < 0
            || quote.CachedInputUsdPerToken is < 0 || quote.CachedInputUsdPerToken > quote.InputUsdPerToken)
        {
            return RuntimeErrors.Fail<ModelResult>("model_quote_invalid");
        }

        var acquired = await capacity.AcquireAsync(request.Scope, pin.Route.Provider, ct);
        if (!acquired.IsSuccess)
        {
            return Result<ModelResult>.Failure(acquired.Error!);
        }

        await using var lease = acquired.Value;
        var allowed = await policy.CheckAsync(request.Scope, request.ModelVersionId, false, ct);
        if (!allowed.IsSuccess)
        {
            return Result<ModelResult>.Failure(allowed.Error!);
        }

        var admission = await calls.ClaimAsync(request, fingerprint, quote, ct);
        if (!admission.IsSuccess)
        {
            return Result<ModelResult>.Failure(admission.Error!);
        }

        return admission.Value switch
        {
            ExistingCall existing => Replay(existing.Receipt, fingerprint),
            SendGranted granted when granted.Permit.Scope == request.Scope && granted.Permit.CallId == request.CallId
                && granted.Permit.Fence != Guid.Empty && granted.Permit.Quote == quote =>
                await dispatch.SendOnceAsync(request, granted.Permit, pin, ct),
            SendGranted => RuntimeErrors.Fail<ModelResult>("model_receipt_unknown", ErrorKind.UnknownOutcome),
            _ => throw new InvalidOperationException("Unknown model admission.")
        };
    }

    private static Result<ModelResult> Replay(
        ModelCallReceipt receipt,
        string fingerprint)
    {
        if (receipt.Fingerprint != fingerprint)
        {
            return RuntimeErrors.Fail<ModelResult>("model_call_conflict", ErrorKind.Conflict);
        }

        return receipt.State switch
        {
            ModelCallState.Succeeded when receipt.Result is not null => Result<ModelResult>.Success(receipt.Result),
            ModelCallState.Failed when receipt.Failure is not null => Result<ModelResult>.Failure(receipt.Failure),
            _ => RuntimeErrors.Fail<ModelResult>("model_outcome_unknown", ErrorKind.UnknownOutcome)
        };
    }

    internal static string Fingerprint(
        ModelRequest request,
        string manifestDigest) =>
        Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Version = 1,
            request.Scope.Project,
            request.Scope.RunId,
            request.Scope.DeploymentId,
            request.Scope.StepKey,
            request.Scope.InvocationId,
            request.CallId,
            request.ModelVersionId,
            request.BudgetAccountId,
            request.Input,
            request.MaxOutputTokens,
            ManifestDigest = manifestDigest
        })));
}
