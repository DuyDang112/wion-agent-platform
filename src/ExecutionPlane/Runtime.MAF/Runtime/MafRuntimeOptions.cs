using WionAgent.BuildingBlocks.Domain;
namespace WionAgent.Runtime.MAF;

public sealed record MafRuntimeOptions(ProjectScope Scope, string Provider, string Model)
{
    public bool AllowPublishedRoutes { get; init; }
}
