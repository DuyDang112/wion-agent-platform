using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Business.OrderManagement;

public static class OrderConnectorDefinitions
{
    public const string MutationOutput = """
        {"type":"object","required":["orderId","status"],"properties":{"orderId":{"type":"string"},"status":{"type":"string","enum":["recorded"]}},"additionalProperties":false}
        """;

    public static CapabilityDefinition[] All =>
    [
        new() { Name = "orders.http-lookup", Kind = "tool", HandlerKey = "orders.http-lookup.v1",
            InputSchema = OrderManagementModule.OrderInput, OutputSchema = DefaultExecutionProfile.InputSchema },
        new() { Name = "orders.mcp-lookup", Kind = "tool", HandlerKey = "orders.mcp-lookup.v1",
            InputSchema = OrderManagementModule.OrderInput, OutputSchema = DefaultExecutionProfile.InputSchema },
        new() { Name = "orders.record-review", Kind = "tool", HandlerKey = "orders.record-review.v1", ReadOnly = false,
            InputSchema = OrderManagementModule.OrderInput, OutputSchema = MutationOutput }
    ];
}
