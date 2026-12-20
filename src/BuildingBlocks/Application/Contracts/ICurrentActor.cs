using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Application;

/// <summary>Trusted authenticated request context.</summary>
public interface ICurrentActor
{
    /// <summary>Return verified caller identity or fail closed; never derive it from request body.</summary>
    ActorIdentity GetRequiredActor();
}
