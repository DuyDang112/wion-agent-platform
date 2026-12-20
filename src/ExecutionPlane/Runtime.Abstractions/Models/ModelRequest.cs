using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>One logical call; activity retry must reuse CallId. A new billable attempt requires explicit authorization.</summary>
public sealed record ModelRequest(ExecutionScope Scope, Guid CallId, Guid ModelVersionId, Guid BudgetAccountId, ArtifactReference Input, int MaxOutputTokens)
{
    public int Slot { get; init; }
}
