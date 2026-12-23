using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Domain;

public static class GovernanceRules
{
    public static bool ValidPage(
        int? offset,
        int? limit) => offset is not (< 0 or > 10_000) && limit is not (< 1 or > 100);

    public static bool ValidName(string? name) =>
        name is { Length: >= 1 and <= 128 } && !string.IsNullOrWhiteSpace(name);

    public static bool ValidHuman(string? subject) =>
        subject is { Length: > 0 and <= 256 } && !string.IsNullOrWhiteSpace(subject) &&
        !subject.StartsWith("service:", StringComparison.Ordinal);

    public static bool ValidMembership(
        string subject,
        string? role,
        bool organization) =>
        ValidHuman(subject) && (role is null || (organization
            ? role is "admin" or "member"
            : role is "admin" or "reader" or "editor" or "publisher" or "operator"));

    public static bool CanChangeOrganizationAdmin(
        string? previousRole,
        string? newRole,
        bool hasAnotherAdmin) =>
        previousRole != "admin" || newRole == "admin" || hasAnotherAdmin;

    public static bool ValidPermissions(string[]? permissions) =>
        permissions is { Length: >= 1 and <= 4 } && permissions.Distinct().Count() == permissions.Length &&
        permissions.All(permission => permission is "read" or "edit" or "publish" or "operate");

    public static bool ValidRevision(
        long revision,
        bool create = false) => revision >= (create ? 0 : 1) && revision < long.MaxValue;

    public static Result<long> Advance(
        long revision,
        long expectedRevision) =>
        revision == expectedRevision && ValidRevision(expectedRevision)
            ? Result<long>.Success(revision + 1)
            : Result<long>.Failure(GovernanceErrors.Conflict);

    public static bool ValidCredentialLifetime(int days) => days is >= 1 and <= 90;
}
