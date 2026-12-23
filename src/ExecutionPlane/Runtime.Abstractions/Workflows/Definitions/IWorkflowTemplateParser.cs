using WionAgent.BuildingBlocks.Application;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Convert bounded canonical authoring document to typed graph.</summary>
public interface IWorkflowTemplateParser
{
    /// <summary>Reject unknown fields/types, invalid references and unsupported expression grammar; no arbitrary code.</summary>
    Result<WorkflowTemplate> Parse(string canonicalJson);
}
