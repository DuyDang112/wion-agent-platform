namespace WionAgent.ControlPlane.Definitions.Features;

internal static class RouteConsts
{
    internal const string Drafts = "/drafts";

    internal const string GetDraft = Drafts + "/{id:guid}";

    internal const string AgentDrafts = Drafts + "/agents";

    internal const string WorkflowDrafts = Drafts + "/workflows";

    internal const string ImportWorkflowYaml = "/workflows/import-yaml";

    internal const string Catalog = "/catalog";

    internal const string Tasks = "/tasks";
}
