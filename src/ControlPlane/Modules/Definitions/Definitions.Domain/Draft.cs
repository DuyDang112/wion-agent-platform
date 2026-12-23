using System.Text;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Definitions.Domain;

public sealed class Draft
{
    private Draft(
        Guid id,
        DraftContent content,
        long revision,
        bool archived)
    {
        Id = id;
        Content = content;
        Revision = revision;
        Archived = archived;
    }

    public Guid Id
    {
        get;
    }

    public DraftContent Content
    {
        get; private set;
    }

    public long Revision
    {
        get; private set;
    }

    public bool Archived
    {
        get; private set;
    }

    public static Result<Unit> ValidateWrite(
        Guid id,
        long expectedRevision,
        DraftContent content) =>
        id == Guid.Empty || expectedRevision is < 0 or long.MaxValue || !content.IsValid
            ? Result<Unit>.Failure(DraftErrors.Invalid)
            : Result<Unit>.Success(default);

    public static Result<Draft> Create(
        Guid id,
        DraftContent content)
    {
        if (id == Guid.Empty || !content.IsValid)
        {
            return Result<Draft>.Failure(DraftErrors.Invalid);
        }

        return Result<Draft>.Success(new Draft(id, content, 1, false));
    }

    public static Draft Rehydrate(
        Guid id,
        DraftContent content,
        long revision,
        bool archived) =>
        new(id, content, revision, archived);

    public Result<long> Replace(
        DraftContent content,
        long expectedRevision)
    {
        if (!content.IsValid || expectedRevision is < 1 or long.MaxValue)
        {
            return Result<long>.Failure(DraftErrors.Invalid);
        }

        if (Archived || Revision != expectedRevision || Content.Kind != content.Kind)
        {
            return Result<long>.Failure(DraftErrors.Conflict);
        }

        Content = content;
        return Result<long>.Success(++Revision);
    }

    public Result<long> Archive(long expectedRevision)
    {
        if (expectedRevision is < 1 or long.MaxValue)
        {
            return Result<long>.Failure(DraftErrors.Invalid);
        }

        if (Archived || Revision != expectedRevision)
        {
            return Result<long>.Failure(DraftErrors.Conflict);
        }

        Archived = true;
        return Result<long>.Success(++Revision);
    }
}

public sealed record DraftContent(
    string Kind,
    string? Name,
    string Json)
{
    internal bool IsValid =>
        Kind is "agent" or "task" or "workflow" &&
        Name is { Length: >= 1 and <= 128 } &&
        !string.IsNullOrWhiteSpace(Name) &&
        Encoding.UTF8.GetByteCount(Json) <= 65_536;
}
