using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions.Execution;

/// <summary>One immutable project selection per request or activity DI scope.</summary>
public sealed class ProjectScopeSelection
{
    private ProjectScope? _scope;
    public ProjectScope? Scope => _scope;
    public string? Pool { get; private set; }

    public void Bind(ProjectScope scope, string? pool = null)
    {
        if (scope.OrganizationId == Guid.Empty || scope.ProjectId == Guid.Empty ||
            (_scope is { } existing && (existing != scope || Pool != pool)))
            throw new InvalidOperationException("Invalid project scope binding.");
        _scope = scope;
        Pool = pool;
    }
}
