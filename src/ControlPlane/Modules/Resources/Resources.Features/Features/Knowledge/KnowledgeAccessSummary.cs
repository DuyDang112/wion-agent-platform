namespace WionAgent.ControlPlane.Resources.Features;

public sealed record KnowledgeAccessSummary(
    Guid DocumentVersion,
    string Digest,
    bool Enabled);
