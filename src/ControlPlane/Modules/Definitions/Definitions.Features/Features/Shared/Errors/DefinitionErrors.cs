using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Definitions.Features;

internal static class DefinitionErrors
{
    internal static Error DeclarativeAgentRequired
    {
        get;
    } = new(
        "definition_rejected",
        "Only declarative agents can be authored.",
        ErrorKind.Validation);

    internal static Error YamlRejected { get; } = new("yaml_rejected", "YAML rejected.", ErrorKind.Validation);
}
