using Microsoft.Agents.AI;
using Microsoft.Extensions.DependencyInjection;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Models;

namespace WionAgent.Runtime.MAF;

/// <summary>
/// Runs one pinned MAF session within the activity's execution authority.
/// </summary>
internal sealed class MafAgentRuntime(
    MafRuntimeOptions options,
    [FromKeyedServices("wionagent:model")] IExecutionPolicy modelPolicy,
    IPinnedAgentExecutionReader pins,
    IRunJsonArtifacts artifacts,
    MafGuardrails guardrails,
    MafAgentFactory factory,
    MafChatPipeline chatPipeline,
    MafAgentPipeline agentPipeline,
    IModelGateway gateway) : IAgentRuntime
{
    private static readonly TimeSpan InvocationTimeout = TimeSpan.FromSeconds(35);

    public async Task<Result<AgentResult>> ExecuteAsync(
        AgentRequest request,
        CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!request.SideEffectsDisabled || request.DelegationDepth != 0
            || request.Scope.Project != options.Scope
            || request.Scope.RunId == Guid.Empty || request.Scope.DeploymentId == Guid.Empty
            || request.AgentVersionId == Guid.Empty || request.Scope.InvocationId == Guid.Empty
            || request.Scope.RunId != request.BudgetAccountId
            || request.Scope.InvocationId != ExecutionIdentity.ForStep(request.Scope.RunId, request.Scope.StepKey)
            || string.IsNullOrWhiteSpace(request.Scope.StepKey))
        {
            return Result<AgentResult>.Failure(InvocationError("maf_scope_denied", ErrorKind.Forbidden));
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(InvocationTimeout);
        MafInvocationState? invocation = null;

        try
        {
            var prepared = await PrepareInvocationAsync(request, deadline);
            if (!prepared.IsSuccess)
            {
                return Result<AgentResult>.Failure(prepared.Error!);
            }

            invocation = prepared.Value;
            return await RunSessionAsync(invocation, deadline.Token);
        }
        catch (MafCallRejectedException rejected)
        {
            ct.ThrowIfCancellationRequested();
            return Result<AgentResult>.Failure(rejected.Error);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            // Only the gateway knows the receipt state after the handoff.
            var error = invocation?.GatewayMayHaveStarted == true
                ? InvocationError("maf_invocation_deadline", ErrorKind.UnknownOutcome)
                : InvocationError("maf_preflight_deadline", ErrorKind.Unavailable);
            return Result<AgentResult>.Failure(error);
        }
    }

    private async Task<Result<MafInvocationState>> PrepareInvocationAsync(
        AgentRequest request,
        CancellationTokenSource deadline)
    {
        var token = deadline.Token;
        var pinned = await pins
            .GetAsync(request.Scope, token);
        if (!pinned.IsSuccess)
        {
            return Result<MafInvocationState>.Failure(pinned.Error!);
        }

        var pin = pinned.Value;
        if (pin.Function is null)
        {
            deadline.CancelAfter(TimeSpan.FromSeconds(20));
        }

        var route = pin.Route;
        var routeAllowed = options.AllowPublishedRoutes
            || (route.Provider == options.Provider && route.Model == options.Model);
        if (pin.Input != request.Input || route.AgentVersionId != request.AgentVersionId || !routeAllowed)
        {
            return Result<MafInvocationState>.Failure(
                InvocationError("agent_runtime_pin_denied", ErrorKind.Forbidden));
        }

        if (string.IsNullOrWhiteSpace(pin.Schemas.Instruction))
        {
            return Result<MafInvocationState>.Failure(
                InvocationError("agent_instruction_missing", ErrorKind.Validation));
        }

        // Authorize before reading plaintext or invoking a context provider.
        var access = await modelPolicy
            .CheckAsync(request.Scope, route.ModelVersionId, mutation: false, token);
        if (!access.IsSuccess)
        {
            return Result<MafInvocationState>.Failure(access.Error!);
        }

        var prompt = await PreparePromptAsync(request, pin, token);
        if (!prompt.IsSuccess)
        {
            return Result<MafInvocationState>.Failure(prompt.Error!);
        }

        token.ThrowIfCancellationRequested();
        return Result<MafInvocationState>.Success(new(request, pin, prompt.Value));
    }

    private async Task<Result<ModelPrompt>> PreparePromptAsync(
        AgentRequest request,
        PinnedAgentExecution pin,
        CancellationToken ct)
    {
        var referenceCheck = guardrails.ValidateInputReference(request.Input);
        if (!referenceCheck.IsSuccess)
        {
            return Result<ModelPrompt>.Failure(referenceCheck.Error!);
        }

        var input = await artifacts
            .ReadAsync(request.Scope, request.Input, ct);
        if (!input.IsSuccess)
        {
            return Result<ModelPrompt>.Failure(input.Error!);
        }

        var inputCheck = guardrails.ValidateInput(request.Input, input.Value, pin.Schemas);
        if (!inputCheck.IsSuccess)
        {
            return Result<ModelPrompt>.Failure(inputCheck.Error!);
        }

        if (pin.Profile is not null)
        {
            var content = AgentContentPolicy.Screen(input.Value);
            if (!content.IsSuccess)
            {
                return Result<ModelPrompt>.Failure(content.Error!);
            }
        }

        var prompt = ModelPrompt.Create(pin.Schemas, input.Value);
        var promptCheck = guardrails.ValidatePrompt(prompt);
        return promptCheck.IsSuccess
            ? Result<ModelPrompt>.Success(prompt)
            : Result<ModelPrompt>.Failure(promptCheck.Error!);
    }

    private async Task<Result<AgentResult>> RunSessionAsync(
        MafInvocationState invocation,
        CancellationToken ct)
    {
        var request = invocation.Request;
        var pin = invocation.Pin;
        var route = pin.Route;
        var slots = pin.Function is null ? 1 : 2;

        // The guarded client owns the metered adapter and disposes the whole chain.
        var rawClient = new GatewayChatClient(request, route, gateway, artifacts, slots);
        using var guardedClient = chatPipeline.Wrap(rawClient, invocation);
        var agent = factory.Create(guardedClient, invocation);
        agent = agentPipeline.Apply(agent, invocation, () => rawClient.Output);

        var session = await agent.CreateSessionAsync(cancellationToken: ct);
        ct.ThrowIfCancellationRequested();
        _ = await agent
            .RunAsync(MafMessageGuard.CanonicalMessages(invocation.Prompt), session, cancellationToken: ct);

        invocation.EnsureNotRejected();

        // Release requires fresh authorization after the guardrails accept the candidate.
        var access = await modelPolicy
            .CheckAsync(request.Scope, route.ModelVersionId, mutation: false, ct);
        if (!access.IsSuccess)
        {
            return Result<AgentResult>.Failure(access.Error!);
        }

        ct.ThrowIfCancellationRequested();
        return Result<AgentResult>.Success(invocation.GetAcceptedResult(rawClient.Output));
    }

    private static Error InvocationError(
        string code,
        ErrorKind kind) =>
        new(code, "The MAF agent could not complete the pinned invocation.", kind);
}
