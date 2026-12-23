using System.Text.Json;

namespace WionAgent.ControlPlane.Contracts.Definitions;

public sealed record DraftDetail(
    DraftSummary Draft,
    JsonElement Definition);
