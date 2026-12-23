using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Non-executable bootstrap metadata referenced by existing published manifests.</summary>
public static class BootstrapProviderProfiles
{
    public static readonly Guid MockDeploymentId = Guid.Parse("21000000-0000-4000-8000-000000000001");
    public static readonly Guid OpenAiDeploymentId = Guid.Parse("21000000-0000-4000-8000-000000000002");

    internal const string WorkflowType = "wionagent.provider-profile.v1";
    internal const string MetadataQueue = "wionagent.workflow.v3";
    internal static readonly Guid ToolVersionId = Guid.Parse("30000000-0000-4000-8000-000000000001");
    internal static readonly Guid AgentVersionId = Guid.Parse("40000000-0000-4000-8000-000000000001");
    internal static readonly Guid PolicyVersionId = Guid.Parse("70000000-0000-4000-8000-000000000001");

    internal static readonly PublishedAgentSpec Agent = new(
        "Recommend refund eligibility using only the provided order facts. Never issue a refund; require human review.",
        """{"type":"object","required":["orderId","status","refundable"],"properties":{"orderId":{"type":"string"},"status":{"type":"string"},"refundable":{"type":"boolean"}},"additionalProperties":false}""",
        """{"type":"object","required":["decision","reason"],"properties":{"decision":{"type":"string","enum":["eligible","ineligible","review"]},"reason":{"type":"string"}},"additionalProperties":false}""");

    internal static readonly PublishedToolSpec Tool = new("lookup-order", true,
        """{"orderId":"ORD-1001"}""", """{"orderId":"ORD-1001","status":"delivered","refundable":true}""");

    internal static readonly PublishedPolicySpec Policy = new(false, false, 0, 1, false, false);

    public static bool IsProfile(Guid deploymentId) =>
        deploymentId == MockDeploymentId || deploymentId == OpenAiDeploymentId;
}
