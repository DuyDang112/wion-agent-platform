using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Tools;

internal static class MutationDispatchPolicy
{
    internal static bool HostAllows(bool mutation) =>
        !mutation || Environment.GetEnvironmentVariable("WION_ENABLE_MUTATIONS") == "true";

    internal static bool MatchesApprovedEdge(
        string? stepState,
        StepResult? approvalResult,
        ArtifactReference? approvedInput,
        string targetNode,
        ArtifactReference input) =>
        stepState == "completed" && approvalResult is { Status: "completed" }
        && approvalResult.Route == targetNode && approvedInput == input;
}
