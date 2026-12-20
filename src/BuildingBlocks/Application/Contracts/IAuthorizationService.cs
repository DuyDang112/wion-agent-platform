using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Application;

/// <summary>Application-level resource authorization.</summary>
public interface IAuthorizationService
{
    /// <summary>Check project membership, role, resource scope and live revocation.</summary>
    Task<Result<Unit>> AuthorizeAsync(ActorIdentity actor, ProjectScope scope, string permission, CancellationToken ct);
}
