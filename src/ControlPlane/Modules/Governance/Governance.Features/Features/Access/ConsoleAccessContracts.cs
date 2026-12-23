namespace WionAgent.ControlPlane.Governance.Features;

public sealed record ConsoleViewer(
    string Subject,
    string DisplayName,
    bool PlatformAdmin);

public sealed record ConsoleOrganizationAccess(
    DirectoryEntry Organization,
    bool Admin);

public sealed record ConsoleProjectAccess(
    DirectoryEntry Project,
    bool Read,
    bool Edit,
    bool Publish,
    bool Operate,
    bool Admin);
