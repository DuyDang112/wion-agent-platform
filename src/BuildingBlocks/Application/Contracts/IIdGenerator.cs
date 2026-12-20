using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.BuildingBlocks.Application;

/// <summary>Identifier generation outside deterministic orchestration.</summary>
public interface IIdGenerator
{
    /// <summary>Generate a unique stable identifier before transaction; reuse on retry as appropriate.</summary>
    Guid NewId();
}
