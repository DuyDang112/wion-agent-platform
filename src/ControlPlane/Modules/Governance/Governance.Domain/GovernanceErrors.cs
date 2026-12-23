using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Domain;

public static class GovernanceErrors
{
    public static Error Invalid { get; } = new("request_invalid", "Invalid request.", ErrorKind.Validation);

    public static Error Conflict { get; } = new("revision_conflict", "Revision conflict.", ErrorKind.Conflict);

    public static Error Missing { get; } = new("resource_not_found", "Resource not found.", ErrorKind.NotFound);

    public static Error AdminRequired { get; } = Forbidden("admin_required");

    public static Error OrganizationDenied { get; } = Forbidden("organization_access_denied");

    public static Error Forbidden(string code) => new(code, "Permission denied.", ErrorKind.Forbidden);
}
