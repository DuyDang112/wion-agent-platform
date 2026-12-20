using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.MAF;

/// <summary>Native AIFunction adapter, invoked only after a metered, validated intent.
/// Model cannot choose an endpoint, arguments, mutation, or another function.</summary>
internal sealed class MafFunctionMiddleware(IServiceProvider services, IAgentContextReader context, MafGuardrails guardrails)
{
    internal async Task ExecuteAsync(MafInvocationState invocation, string intent, CancellationToken ct)
    {
        if (invocation.Pin.Function is not { } pin || !AgentFunctionIntent.IsValid(intent))
            throw invocation.Reject("maf_function_intent_denied", ErrorKind.Forbidden);
        var live = invocation.Require(await context.ReadAsync(invocation.Request.Scope, false, ct));
        if (!live.Items.SequenceEqual(invocation.Context.Items))
            throw invocation.Reject("maf_function_context_changed", ErrorKind.Forbidden);
        if (services.GetKeyedService<IToolInvoker>(McpToolBinding.DispatchKey(pin.Handler)) is not { } invoker)
            throw invocation.Reject("maf_function_unavailable", ErrorKind.Unavailable);

        async Task<string> Execute(CancellationToken token)
        {
            var request = new ToolRequest(invocation.Request.Scope, pin.VersionId,
                invocation.Request.Input, null, true);
            var result = invocation.Require(await invoker.InvokeAsync(request, token));
            if (result.State != ActionState.Confirmed || result.Output is null)
                throw invocation.Reject("maf_function_outcome_unknown", ErrorKind.UnknownOutcome);
            return "confirmed"; // Read authoritative receipt below, not model-returned function content.
        }

        var function = AIFunctionFactory.Create((Func<CancellationToken, Task<string>>)Execute,
            new AIFunctionFactoryOptions { Name = AgentFunctionIntent.Name, Description = "Run the pinned read-only tool with admitted input." });
        await function.InvokeAsync(new AIFunctionArguments(), ct);
        var snapshot = invocation.Require(await context.ReadAsync(invocation.Request.Scope, true, ct));
        invocation.Require(guardrails.ValidateContext(invocation.Pin, snapshot));
        invocation.CompleteFunction(snapshot);
    }
}
