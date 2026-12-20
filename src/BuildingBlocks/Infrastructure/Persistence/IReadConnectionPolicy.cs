using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Infrastructure;

/// <summary>EF Core query setup boundary.</summary>
public interface IReadConnectionPolicy
{
    /// <summary>Require tenant-scoped no-tracking context and RLS; enforce project scope in queries.</summary>
    Task VerifyReadScopeAsync(ProjectScope scope, CancellationToken ct);
}
