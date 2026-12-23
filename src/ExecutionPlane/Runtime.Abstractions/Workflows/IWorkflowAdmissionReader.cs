using WionAgent.BuildingBlocks.Domain;
namespace WionAgent.Runtime.Abstractions;

public interface IWorkflowAdmissionReader
{
    /// <summary>Verify the exact committed admission.</summary>
    Task<bool> IsAdmittedAsync(WorkflowStart request, CancellationToken ct);
    /// <summary>Read the admitted run and immutable engine handle, scoped to its authorized tenant.</summary>
    Task<AdmittedRun?> GetAdmittedAsync(ProjectScope scope, Guid runId, CancellationToken ct);
}
public sealed record AdmittedRun(WorkflowStart Start, string Status, string? TemporalRunId)
{
    public Guid? CancellationCommandId { get; init; }
}
