namespace WionAgent.ControlPlane.Governance.Features;

public sealed record ProjectSettings(
    long Revision,
    bool AdmissionsEnabled,
    bool AllowMock,
    bool AllowOpenAi,
    string DefaultProvider,
    bool AllowMutations,
    decimal MaxRunBudgetUsd,
    int MaxActiveRuns,
    bool AllowAnthropic = false,
    bool AllowLocal = false);
