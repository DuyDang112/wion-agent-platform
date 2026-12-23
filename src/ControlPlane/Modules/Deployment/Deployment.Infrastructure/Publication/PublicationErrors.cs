using WionAgent.BuildingBlocks.Domain;
using WionAgent.Workflow.Planning;

namespace WionAgent.ControlPlane.Deployment.Infrastructure;

internal static class PublicationErrors
{
    internal static readonly Error Conflict = new("revision_conflict", "Draft revision changed.", ErrorKind.Conflict);

    internal static readonly Error Invalid = new("request_invalid", "Invalid request.", ErrorKind.Validation);

    internal static readonly Error Denied =
        new("publish_forbidden", "Publish permission required.", ErrorKind.Forbidden);

    internal static Error Rejected(DefinitionException exception) =>
        new("definition_rejected", exception.Message[..Math.Min(512, exception.Message.Length)], ErrorKind.Validation);
}
