namespace WionAgent.ControlPlane.Governance.Features;

public sealed record CreateOrganization(
    Guid Id,
    string Name,
    decimal BudgetUsd);

public sealed record CreateProject(
    Guid Id,
    string Name,
    decimal BudgetUsd);

public sealed record DirectoryEntry(
    Guid Id,
    string Name,
    DateTimeOffset CreatedAt);

public sealed record RenameDirectoryEntry(
    string Name,
    string ExpectedName);

internal sealed record CreatedDirectoryEntry(
    Guid Id,
    string Location);
