using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Closed DSL types; add new kinds only with interpreter version and replay tests.</summary>
public enum NodeKind
{
    Agent,
    Tool,
    Rule,
    Approval,
    Wait,
    Join,
    Evaluation,
    End
}
