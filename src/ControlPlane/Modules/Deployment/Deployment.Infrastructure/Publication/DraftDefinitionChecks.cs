using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Planning;
using WionAgent.Workflow.Planning.Workflows;

namespace WionAgent.ControlPlane.Deployment.Infrastructure;

internal sealed class DraftDefinitionChecks(
    PublicationDatabase database,
    IDefinitionCatalog catalog,
    TaskPublisher tasks) : IDraftDefinitionChecks
{
    public async Task<Result<Unit>> CheckAgentAsync(
        CapabilityDefinition definition,
        CancellationToken cancellationToken)
    {
        try
        {
            await ValidateAgentAsync(definition, cancellationToken);
            return Result<Unit>.Success(default);
        }
        catch (DefinitionException exception)
        {
            return Result<Unit>.Failure(Rejected(exception));
        }
    }

    public async Task<Result<Unit>> CheckTaskAsync(
        TaskDefinition definition,
        CancellationToken cancellationToken)
    {
        try
        {
            await tasks.CompileDraftAsync(definition, cancellationToken);
            return Result<Unit>.Success(default);
        }
        catch (DefinitionException exception)
        {
            return Result<Unit>.Failure(Rejected(exception));
        }
    }

    private async Task ValidateAgentAsync(
        CapabilityDefinition agent,
        CancellationToken cancellationToken)
    {
        if (agent is null || agent.Kind != "agent" || agent.HandlerKey is not null)
        {
            throw new DefinitionException("Only declarative agents can be authored.");
        }

        // Compile a synthetic one-agent graph, including its pinned function dependency.
        var probe = new WorkflowDefinition
        {
            Name = "agent-validation",
            Version = 1,
            Entrypoint = "agent",
            InputSchema = agent.InputSchema,
            MaxModelCalls = 2,
            MaxCostUsd = 1,
            Nodes =
            [
                new()
                {
                    Id = "agent",
                    Type = "agent",
                    Uses = agent.Reference,
                    Next = "done",
                    TimeoutSeconds = 40
                },
                new() { Id = "done", Type = "end", InputFrom = "agent", Outcome = "completed" }
            ]
        };
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var session = database.Use(connection, transaction);
        var registry = await McpRegistry.ReadCapabilitiesAsync(
            connection,
            transaction,
            session.Scope,
            agent.AgentProfile?.ReadOnlyFunction is { } function ? [function] : [],
            cancellationToken);
        if (agent.ModelVersionId is { } model &&
            await ModelRegistry.ReadAsync(connection, transaction, session.Scope, model, cancellationToken) is null)
        {
            throw new DefinitionException("Agent model is not entitled.");
        }

        _ = new WorkflowPlanCompiler().Compile(probe, [.. catalog.Capabilities, .. registry, agent]);
    }

    private static Error Rejected(DefinitionException exception) =>
        new("definition_rejected", exception.Message[..Math.Min(512, exception.Message.Length)], ErrorKind.Validation);
}
