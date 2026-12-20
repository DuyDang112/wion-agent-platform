using Microsoft.Agents.AI;
using Microsoft.Extensions.DependencyInjection;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.MAF;

/// <summary>Platform execution boundary. MAF drives one agent run; WionAgent
/// owns scope, version pins, cancellation, artifact acceptance and live release.</summary>
internal sealed class MafAgentInvoker(
    MafRuntimeOptions options,
    [FromKeyedServices("wionagent:model")] IExecutionPolicy modelPolicy,
    IPinnedAgentExecutionReader pins,
    IRunJsonArtifacts artifacts,
    MafGuardrails guardrails,
    MafAgentFactory factory,
    MafChatPipeline chatPipeline,
    MafAgentPipeline agentPipeline) : IMafAgentInvoker
{
    private static readonly TimeSpan InvocationTimeout = TimeSpan.FromSeconds(35);

    public async Task<Result<AgentResult>> InvokeAsync(
        AgentRequest request, IModelGateway models, IToolInvoker tools, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!request.SideEffectsDisabled || request.DelegationDepth != 0
            || request.Scope.Project != options.Scope
            || request.Scope.RunId == Guid.Empty || request.Scope.DeploymentId == Guid.Empty
            || request.AgentVersionId == Guid.Empty || request.Scope.InvocationId == Guid.Empty
            || request.Scope.RunId != request.BudgetAccountId
            || request.Scope.InvocationId != ExecutionIdentity.ForStep(request.Scope.RunId, request.Scope.StepKey)
            || string.IsNullOrWhiteSpace(request.Scope.StepKey)
            || !ReferenceEquals(tools, DisabledMafTools.Instance))
            return Fail("maf_scope_denied", ErrorKind.Forbidden);

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(InvocationTimeout);
        var token = deadline.Token;
        MafInvocationState? invocation = null;

        try
        {
            var pinned = await pins.GetAsync(request.Scope, token);
            if (!pinned.IsSuccess)
                return Fail(pinned.Error!);
            var pin = pinned.Value;
            if (pin.Function is null) deadline.CancelAfter(TimeSpan.FromSeconds(20));
            var route = pin.Route;
            if (pin.Input != request.Input || route.AgentVersionId != request.AgentVersionId
                || (!options.AllowPublishedRoutes && (route.Provider != options.Provider || route.Model != options.Model)))
                return Fail("agent_runtime_pin_denied", ErrorKind.Forbidden);
            if (string.IsNullOrWhiteSpace(pin.Schemas.Instruction))
                return Fail("agent_instruction_missing", ErrorKind.Validation);

            // Authorize BEFORE reading plaintext or invoking a context provider.
            var access = await modelPolicy.CheckAsync(request.Scope, route.ModelVersionId, mutation: false, token);
            if (!access.IsSuccess)
                return Fail(access.Error!);

            var referenceCheck = guardrails.ValidateInputReference(request.Input);
            if (!referenceCheck.IsSuccess)
                return Fail(referenceCheck.Error!);
            var input = await artifacts.ReadAsync(request.Scope, request.Input, token);
            if (!input.IsSuccess)
                return Fail(input.Error!);
            var inputCheck = guardrails.ValidateInput(request.Input, input.Value, pin.Schemas);
            if (!inputCheck.IsSuccess)
                return Fail(inputCheck.Error!);

            if (pin.Profile is not null)
            {
                var content = AgentContentPolicy.Screen(input.Value);
                if (!content.IsSuccess) return Fail(content.Error!);
            }
            var prompt = MafPrompt.Create(pin.Schemas, input.Value);
            var promptCheck = guardrails.ValidatePrompt(prompt);
            if (!promptCheck.IsSuccess)
                return Fail(promptCheck.Error!);
            token.ThrowIfCancellationRequested();

            invocation = new MafInvocationState(request, pin, prompt);

            // No raw SDK provider. Retain the current metered GatewayChatClient.
            // ChatPipeline.Wrap owns the existing gateway adapter and the using
            // disposes the whole chain. Do not double-dispose rawClient.
            var rawClient = new GatewayChatClient(request, route, models, artifacts, pin.Function is null ? 1 : 2);
            using var guardedClient = chatPipeline.Wrap(rawClient, invocation);
            var agent = factory.Create(guardedClient, invocation);
            agent = agentPipeline.Apply(agent, invocation, () => rawClient.Output);

            var session = await agent.CreateSessionAsync(cancellationToken: token);
            token.ThrowIfCancellationRequested();
            _ = await agent.RunAsync(
                MafMessageGuard.CanonicalMessages(prompt),
                session, cancellationToken: token);

            // Fail closed even if middleware is skipped or a framework catches
            // a rejection. No accepted marker == no valid AgentResult.
            invocation.EnsureNotRejected();

            // Fresh release authorization independent of the immutable snapshot.
            // Gateway separately authorizes and reserves before every send.
            access = await modelPolicy.CheckAsync(request.Scope, route.ModelVersionId, mutation: false, token);
            if (!access.IsSuccess)
                return Fail(access.Error!);
            token.ThrowIfCancellationRequested();

            // No memory write or tool side-effect. Accepted memory writes, if
            // enabled by a future policy, belong to an authorized durable activity.
            return Result<AgentResult>.Success(invocation.GetAcceptedResult(rawClient.Output));
        }
        catch (MafCallRejectedException rejected)
        {
            ct.ThrowIfCancellationRequested();
            return Fail(rejected.Error);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && deadline.IsCancellationRequested)
        {
            // More precise than marking "sent" before RunAsync: context provider
            // timeout before the decorated gateway handoff is a preflight timeout.
            // Forwarded is still conservative; only the gateway knows receipt state.
            return invocation?.GatewayMayHaveStarted == true
                ? Fail("maf_invocation_deadline", ErrorKind.UnknownOutcome)
                : Fail("maf_preflight_deadline", ErrorKind.Unavailable);
        }

        // Caller cancellation propagates. Infrastructure failures propagate.
        // No automatic retry or cost settlement at the MAF layer.
    }

    private static Result<AgentResult> Fail(Error error) => Result<AgentResult>.Failure(error);
    private static Result<AgentResult> Fail(string code, ErrorKind kind) =>
        Fail(new(code, "The MAF agent could not complete the pinned invocation.", kind));
}
