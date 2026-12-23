using Microsoft.EntityFrameworkCore;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Definitions.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;

namespace WionAgent.ControlPlane.Definitions.Features;

internal static class DraftChanges
{
    internal static async Task<Result<DraftRevision>> CreateAsync(
        this ControlWriteDbContext context,
        ProjectScope scope,
        Guid id,
        DraftContent content,
        string actor,
        CancellationToken cancellationToken)
    {
        var created = Draft.Create(id, content);
        if (!created.IsSuccess)
        {
            return Result<DraftRevision>.Failure(created.Error!);
        }

        var row = created.Value.ToRow(scope);
        context.Drafts.Add(row);
        return await context.CommitDraftAsync(row, actor, "draft.created", cancellationToken);
    }

    internal static async Task<Result<DraftRevision>> ReplaceAsync(
        this ControlWriteDbContext context,
        DraftsRow? row,
        DraftContent content,
        long expectedRevision,
        string actor,
        CancellationToken cancellationToken)
    {
        if (row is null)
        {
            return Result<DraftRevision>.Failure(DraftErrors.Conflict);
        }

        var draft = row.ToDomain();
        var updated = draft.Replace(content, expectedRevision);
        if (!updated.IsSuccess)
        {
            return Result<DraftRevision>.Failure(updated.Error!);
        }

        row.ApplyEdit(draft, await context.ReadDraftTimestampAsync(cancellationToken));
        return await context.CommitDraftAsync(row, actor, "draft.updated", cancellationToken);
    }

    internal static async Task<Result<DraftRevision>> CommitDraftAsync(
        this ControlWriteDbContext context,
        DraftsRow row,
        string actor,
        string action,
        CancellationToken cancellationToken)
    {
        context.Audit.Add(row.ToAudit(actor, action));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
            when (exception.Entries.Count == 1 && exception.Entries[0].Entity == row)
        {
            context.ChangeTracker.Clear();
            return Result<DraftRevision>.Failure(DraftErrors.Conflict);
        }
        catch (DbUpdateException exception)
            when (action == "draft.created" && exception.InnerException is PostgresException
            {
                SqlState: PostgresErrorCodes.UniqueViolation,
                SchemaName: "control",
                TableName: "drafts",
                ConstraintName: "drafts_pkey"
            })
        {
            context.ChangeTracker.Clear();
            return Result<DraftRevision>.Failure(DraftErrors.Conflict);
        }

        return Result<DraftRevision>.Success(new DraftRevision(row.Id, row.Revision));
    }
}

internal sealed record DraftRevision(
    Guid Id,
    long Revision);
