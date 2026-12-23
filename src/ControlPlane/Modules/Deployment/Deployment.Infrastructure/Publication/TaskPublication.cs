using System.Text.Json;
using NpgsqlTypes;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Planning;
using WionAgent.Workflow.Planning.Tasks;

namespace WionAgent.ControlPlane.Deployment.Infrastructure;

public sealed record TaskPublication(
    Guid VersionId,
    string Digest,
    string Reference);

public sealed class TaskPublisher(
    PublicationDatabase database,
    IDefinitionCatalog catalog,
    IDefinitionSnapshotReader drafts)
{
    public async Task<Result<TaskPublication>> ValidateAsync(
        TaskDefinition request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Result<TaskPublication>.Success(Describe(await CompileDraftAsync(request, cancellationToken)));
        }
        catch (DefinitionException exception)
        {
            return Result<TaskPublication>.Failure(PublicationErrors.Rejected(exception));
        }
    }

    public async Task<CapabilityDefinition> CompileDraftAsync(
        TaskDefinition request,
        CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var session = database.Use(connection, transaction);
        await DeclarativeTaskStore.LockProjectAsync(connection, transaction, session.Scope, false, cancellationToken);
        return await CompileAsync(session, request, cancellationToken);
    }

    public async Task<Result<TaskPublication>> PublishAsync(
        Guid id,
        long revision,
        PublicationActor actor,
        CancellationToken cancellationToken)
    {
        var snapshot = await drafts.ReadAsync(id, "task", revision, cancellationToken);
        if (snapshot is null)
        {
            return Result<TaskPublication>.Failure(PublicationErrors.Conflict);
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var session = database.Use(connection, transaction);
        if (!await PublicationAuthority.LockAsync(session, actor, cancellationToken))
        {
            return Result<TaskPublication>.Failure(PublicationErrors.Denied);
        }

        await DeclarativeTaskStore.LockProjectAsync(connection, transaction, session.Scope, true, cancellationToken);
        if (await PublicationDrafts.LockAsync(session, snapshot, true, cancellationToken) is null)
        {
            return Result<TaskPublication>.Failure(PublicationErrors.Conflict);
        }

        var definition = JsonSerializer.Deserialize<TaskDefinition>(snapshot.Body, DraftJson.Options);
        if (definition is null || definition.Kind == "mcp")
        {
            return Result<TaskPublication>.Failure(PublicationErrors.Invalid);
        }

        try
        {
            var result = await StageAsync(session, definition, snapshot, actor, cancellationToken);
            if (!result.IsSuccess)
            {
                return result;
            }

            if (!await PublicationAuthority.StillAllowsAsync(session, actor, cancellationToken))
            {
                return Result<TaskPublication>.Failure(PublicationErrors.Denied);
            }

            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (DefinitionException exception)
        {
            return Result<TaskPublication>.Failure(PublicationErrors.Rejected(exception));
        }
    }

    private async Task<Result<TaskPublication>> StageAsync(
        PublicationSession session,
        TaskDefinition definition,
        DefinitionDraftSnapshot draft,
        PublicationActor actor,
        CancellationToken cancellationToken)
    {
        var capability = await CompileAsync(session, definition, cancellationToken);
        var metadata = Describe(capability);
        if (catalog.Capabilities.Any(registered => registered.Reference == metadata.Reference) ||
            await TaskReleaseRows.ReferenceConflictsAsync(session, capability, metadata, cancellationToken))
        {
            return Result<TaskPublication>.Failure(PublicationErrors.Conflict);
        }

        await DefinitionPublisher.PublishCapabilityInTransactionAsync(
            session.Connection, session.Transaction, session.Scope, capability, cancellationToken);
        var status = await TaskReleaseRows.InsertAsync(
            session, draft, capability, definition.Kind, metadata.VersionId, cancellationToken);
        if (status == TaskReleaseStatus.Conflict)
        {
            return Result<TaskPublication>.Failure(PublicationErrors.Conflict);
        }

        if (status == TaskReleaseStatus.Created)
        {
            await session.AuditAsync(
                actor.Subject, "task.published", metadata.VersionId, draft.Revision, cancellationToken);
        }

        await TaskReleaseRows.MarkDraftAsync(session, draft, cancellationToken);
        return Result<TaskPublication>.Success(metadata);
    }

    private static async Task<CapabilityDefinition> CompileAsync(
        PublicationSession session,
        TaskDefinition definition,
        CancellationToken cancellationToken)
    {
        if (definition?.Spec is null)
        {
            throw new DefinitionException("Task specification required.");
        }

        BoundHttpOperation? operation = null;
        CapabilityDefinition? mcp = null;
        if (definition.Kind == "http" && definition.Spec is { ConnectionRef: { } service, OperationRef: { } reference })
        {
            operation = await DeclarativeTaskStore.ResolveOperationAsync(
                session.Connection, session.Transaction, session.Scope, service, reference, cancellationToken);
        }

        if (definition.Kind == "mcp" && definition.Spec.ToolRef is { } tool)
        {
            var tools = await WorkflowAuthoringCompiler.ReadMcpAsync(session, [tool], cancellationToken);
            if (tools.Length == 1)
            {
                mcp = tools[0];
            }
        }
        return TaskDefinitionCompiler.Normalize(definition, operation, mcp);
    }

    private static TaskPublication Describe(CapabilityDefinition capability)
    {
        var pin = DefinitionContent.Pin(capability);
        return new(pin.Id, pin.Digest, capability.Reference);
    }
}
