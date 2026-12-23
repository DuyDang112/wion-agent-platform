using System.Text.Json;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Contracts.Definitions;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Workflow.Planning;
using WionAgent.Workflow.Definitions;

namespace WionAgent.ControlPlane.Deployment.Infrastructure;

public sealed record WorkflowDraftRevision(
    Guid Id,
    long Revision);

public sealed class WorkflowPublication
{
    private readonly PublicationDatabase database;

    private readonly IDefinitionSnapshotReader drafts;

    private readonly WorkflowAuthoringCompiler compiler;

    internal WorkflowPublication(
        PublicationDatabase database,
        IDefinitionSnapshotReader drafts,
        WorkflowAuthoringCompiler compiler)
    {
        this.database = database;
        this.drafts = drafts;
        this.compiler = compiler;
    }

    public Task<Result<Guid>> PublishAsync(
        AuthoringRequest request,
        PublicationActor actor,
        CancellationToken cancellationToken) => PublishCoreAsync(request, null, actor, cancellationToken);

    public Task<Result<Guid>> PublishDraftAsync(
        WorkflowDraftRevision draft,
        PublicationActor actor,
        CancellationToken cancellationToken) => PublishCoreAsync(null, draft, actor, cancellationToken);

    public Task<Result<CompiledWorkflowPlan>> ValidateAsync(
        AuthoringRequest request,
        CancellationToken cancellationToken) => ValidateCoreAsync(request, null, cancellationToken);

    public Task<Result<CompiledWorkflowPlan>> ValidateDraftAsync(
        WorkflowDraftRevision draft,
        CancellationToken cancellationToken) => ValidateCoreAsync(null, draft, cancellationToken);

    private async Task<Result<Guid>> PublishCoreAsync(
        AuthoringRequest? bundle,
        WorkflowDraftRevision? requestedDraft,
        PublicationActor actor,
        CancellationToken cancellationToken)
    {
        var snapshot = await ReadDraftAsync(requestedDraft, cancellationToken);
        if (requestedDraft is not null && snapshot is null)
        {
            return Result<Guid>.Failure(PublicationErrors.Conflict);
        }

        var request = bundle ?? ReadBundle(snapshot!);
        var agents = ExistingDeployment(snapshot).HasValue
            ? null
            : await compiler.ReadAgentsAsync(request, cancellationToken);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var session = database.Use(connection, transaction);
        var prepared = agents is null ? null : await compiler.PrepareAsync(session, request, agents, cancellationToken);

        if (!await PublicationAuthority.LockAsync(session, actor, cancellationToken))
        {
            return Result<Guid>.Failure(PublicationErrors.Denied);
        }

        await LockProjectAsync(session, cancellationToken);
        var draft = snapshot is null
            ? null
            : await PublicationDrafts.LockAsync(session, snapshot, true, cancellationToken);
        if (snapshot is not null && draft is null)
        {
            return Result<Guid>.Failure(PublicationErrors.Conflict);
        }

        if (ExistingDeployment(draft) is { } deployment)
        {
            return await PublicationAuthority.StillAllowsAsync(session, actor, cancellationToken)
                ? Result<Guid>.Success(deployment)
                : Result<Guid>.Failure(PublicationErrors.Denied);
        }

        // A previously published revision cannot lose its marker while its revision stays the same.
        if (prepared is null)
        {
            return Result<Guid>.Failure(PublicationErrors.Conflict);
        }

        return await CommitAsync(session, prepared, request, draft, actor, cancellationToken);
    }

    private async Task<Result<Guid>> CommitAsync(
        PublicationSession session,
        Result<CompiledPublication> prepared,
        AuthoringRequest request,
        DefinitionDraftSnapshot? draft,
        PublicationActor actor,
        CancellationToken cancellationToken)
    {
        var pinned = await AuthorizeAsync(session, prepared, request, cancellationToken);
        if (!pinned.IsSuccess)
        {
            return Result<Guid>.Failure(pinned.Error!);
        }

        try
        {
            var id = await database.Writer.PublishPreparedAsync(
                session.Connection,
                session.Transaction,
                session.Scope,
                prepared.Value.Workflow,
                pinned.Value.Provider,
                cancellationToken,
                pinned.Value.VersionId);
            if (draft is not null)
            {
                await PublicationDrafts.MarkWorkflowAsync(session, draft, id, cancellationToken);
            }

            await session.AuditAsync(actor.Subject, draft is null ? "deployment.published" : "draft.published",
                draft?.Id ?? id, draft?.Revision, cancellationToken);
            if (!await PublicationAuthority.StillAllowsAsync(session, actor, cancellationToken))
            {
                return Result<Guid>.Failure(PublicationErrors.Denied);
            }

            await session.Transaction.CommitAsync(cancellationToken);
            return Result<Guid>.Success(id);
        }
        catch (DefinitionException exception)
        {
            return Result<Guid>.Failure(PublicationErrors.Rejected(exception));
        }
    }

    private async Task<Result<CompiledWorkflowPlan>> ValidateCoreAsync(
        AuthoringRequest? bundle,
        WorkflowDraftRevision? requestedDraft,
        CancellationToken cancellationToken)
    {
        var snapshot = await ReadDraftAsync(requestedDraft, cancellationToken);
        if (requestedDraft is not null && snapshot is null)
        {
            return Result<CompiledWorkflowPlan>.Failure(PublicationErrors.Conflict);
        }

        var request = bundle ?? ReadBundle(snapshot!);
        var agents = await compiler.ReadAgentsAsync(request, cancellationToken);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var session = database.Use(connection, transaction);
        var prepared = await compiler.PrepareAsync(session, request, agents, cancellationToken);

        await LockProjectAsync(session, cancellationToken);
        if (snapshot is not null &&
            await PublicationDrafts.LockAsync(session, snapshot, false, cancellationToken) is null)
        {
            return Result<CompiledWorkflowPlan>.Failure(PublicationErrors.Conflict);
        }

        var pinned = await AuthorizeAsync(session, prepared, request, cancellationToken);
        return pinned.IsSuccess
            ? Result<CompiledWorkflowPlan>.Success(prepared.Value.Workflow.Plan)
            : Result<CompiledWorkflowPlan>.Failure(pinned.Error!);
    }

    private static async Task<Result<PublicationModel>> AuthorizeAsync(
        PublicationSession session,
        Result<CompiledPublication> prepared,
        AuthoringRequest request,
        CancellationToken cancellationToken)
    {
        if (!prepared.IsSuccess)
        {
            return Result<PublicationModel>.Failure(prepared.Error!);
        }

        foreach (var agent in prepared.Value.Agents)
        {
            if (await PublicationDrafts.LockAsync(session, agent, false, cancellationToken) is null)
            {
                return Result<PublicationModel>.Failure(PublicationErrors.Conflict);
            }
        }

        try
        {
            var model = await WorkflowPublicationPolicy.AuthorizeAsync(
                session, prepared.Value, request.Provider, request.ModelVersionId, cancellationToken);
            return Result<PublicationModel>.Success(model);
        }
        catch (DefinitionException exception)
        {
            return Result<PublicationModel>.Failure(PublicationErrors.Rejected(exception));
        }
    }

    private Task<DefinitionDraftSnapshot?> ReadDraftAsync(
        WorkflowDraftRevision? draft,
        CancellationToken cancellationToken) => draft is null
        ? Task.FromResult<DefinitionDraftSnapshot?>(null)
        : drafts.ReadAsync(draft.Id, "workflow", draft.Revision, cancellationToken);

    private static Task LockProjectAsync(
        PublicationSession session,
        CancellationToken cancellationToken) => DeclarativeTaskStore.LockProjectAsync(
        session.Connection, session.Transaction, session.Scope, false, cancellationToken);

    private static Guid? ExistingDeployment(DefinitionDraftSnapshot? draft) =>
        draft is not null && draft.PublishedRevision == draft.Revision ? draft.PublishedDeployment : null;

    private static AuthoringRequest ReadBundle(DefinitionDraftSnapshot draft) =>
        JsonSerializer.Deserialize<AuthoringRequest>(draft.Body, DraftJson.Options)!;
}
