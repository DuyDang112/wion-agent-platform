using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.ControlPlane.Governance.Domain;

public sealed record AdmissionPolicy(
    long Revision,
    bool AdmissionsEnabled,
    bool AllowMock,
    bool AllowOpenAi,
    string DefaultProvider,
    bool AllowMutations,
    decimal MaxRunBudgetUsd,
    int MaxActiveRuns,
    bool AllowAnthropic,
    bool AllowLocal)
{
    public bool IsValid =>
        GovernanceRules.ValidRevision(Revision) && BudgetPolicy.ValidAmount(MaxRunBudgetUsd) &&
        MaxRunBudgetUsd <= 100 && MaxActiveRuns is >= 1 and <= 10_000 &&
        (DefaultProvider == "mock" && AllowMock || DefaultProvider == "openai" && AllowOpenAi);

    public Result<AdmissionPolicy> ChangeFrom(long currentRevision)
    {
        if (!IsValid)
        {
            return Result<AdmissionPolicy>.Failure(GovernanceErrors.Invalid);
        }

        var revision = GovernanceRules.Advance(currentRevision, Revision);
        return revision.IsSuccess
            ? Result<AdmissionPolicy>.Success(this with
            {
                Revision = revision.Value
            })
            : Result<AdmissionPolicy>.Failure(revision.Error!);
    }
}
