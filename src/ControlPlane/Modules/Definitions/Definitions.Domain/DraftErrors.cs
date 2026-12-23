using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Definitions.Domain;

public static class DraftErrors
{
    public static Error Invalid { get; } = new("request_invalid", "Invalid draft.", ErrorKind.Validation);

    public static Error Conflict { get; } = new("revision_conflict", "Draft revision conflict.", ErrorKind.Conflict);

    public static Error NotFound { get; } = new("resource_not_found", "Draft not found.", ErrorKind.NotFound);
}
