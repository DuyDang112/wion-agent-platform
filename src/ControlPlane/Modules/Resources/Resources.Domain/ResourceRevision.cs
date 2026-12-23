using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Resources.Domain;

public static class ResourceRevision
{
    public static Error Conflict
    {
        get;
    } = new(
        "revision_conflict",
        "Revision conflict.",
        ErrorKind.Conflict);

    public static bool IsValid(
        long revision,
        bool allowCreate = false) =>
        revision >= (allowCreate ? 0 : 1) && revision < long.MaxValue;

    public static Result<long> Advance(
        long original,
        long expected) =>
        original == expected && IsValid(expected)
            ? Result<long>.Success(original + 1)
            : Result<long>.Failure(Conflict);
}
