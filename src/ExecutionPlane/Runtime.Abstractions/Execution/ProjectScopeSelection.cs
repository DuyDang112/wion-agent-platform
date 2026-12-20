using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions.Execution;

/// <summary>One immutable project selection per request or activity DI scope.</summary>
public sealed class ProjectScopeSelection
{
    private ProjectScope? _scope;
    public ProjectScope? Scope => _scope;

    public void Bind(ProjectScope scope)
    {
        if (scope.OrganizationId == Guid.Empty || scope.ProjectId == Guid.Empty ||
            (_scope is { } existing && existing != scope))
            throw new InvalidOperationException("Invalid project scope binding.");
        _scope = scope;
    }
}
