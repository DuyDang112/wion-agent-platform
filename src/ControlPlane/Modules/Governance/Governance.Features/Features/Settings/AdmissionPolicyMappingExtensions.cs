using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;

namespace WionAgent.ControlPlane.Governance.Features;

internal static class AdmissionPolicyMappingExtensions
{
    internal static AdmissionPolicy ToPolicy(this ProjectSettings request) =>
        new(
            request.Revision,
            request.AdmissionsEnabled,
            request.AllowMock,
            request.AllowOpenAi,
            request.DefaultProvider,
            request.AllowMutations,
            request.MaxRunBudgetUsd,
            request.MaxActiveRuns,
            request.AllowAnthropic,
            request.AllowLocal);

    internal static ProjectSettings ToResponse(this ProjectSettingsRow row) =>
        new(
            row.Revision,
            row.AdmissionsEnabled,
            row.AllowMock,
            row.AllowOpenai,
            row.DefaultProvider,
            row.AllowMutations,
            row.MaxRunBudgetUsd,
            row.MaxActiveRuns,
            row.AllowAnthropic,
            row.AllowLocal);

    internal static void Apply(
        this ProjectSettingsRow row,
        AdmissionPolicy policy)
    {
        row.Revision = policy.Revision;
        row.AdmissionsEnabled = policy.AdmissionsEnabled;
        row.AllowMock = policy.AllowMock;
        row.AllowOpenai = policy.AllowOpenAi;
        row.DefaultProvider = policy.DefaultProvider;
        row.AllowMutations = policy.AllowMutations;
        row.MaxRunBudgetUsd = policy.MaxRunBudgetUsd;
        row.MaxActiveRuns = policy.MaxActiveRuns;
        row.AllowAnthropic = policy.AllowAnthropic;
        row.AllowLocal = policy.AllowLocal;
    }
}
