using Microsoft.Extensions.DependencyInjection;
using WionAgent.Business.Sdk;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Business.OrderManagement;

public sealed class OrderManagementModule : IBusinessModule
{
    public const string OrderInput = """
        {"type":"object","required":["orderId"],"properties":{"orderId":{"type":"string"}},"additionalProperties":false}
        """;

    public static CapabilityDefinition Lookup => new()
    {
        Name = "orders.lookup",
        Kind = "activity",
        HandlerKey = "orders.lookup.v1",
        InputSchema = OrderInput,
        OutputSchema = DefaultExecutionProfile.InputSchema
    };

    public static CapabilityDefinition Advisor => new()
    {
        Name = "orders.refund-advisor",
        Kind = "agent",
        Instruction = DefaultExecutionProfile.Instruction,
        InputSchema = DefaultExecutionProfile.InputSchema,
        OutputSchema = DefaultExecutionProfile.OutputSchema
    };

    public static CapabilityDefinition OrderTool => new()
    {
        Name = "orders.lookup-tool",
        Kind = "tool",
        HandlerKey = "orders.lookup-tool.v1",
        InputSchema = OrderInput,
        OutputSchema = DefaultExecutionProfile.InputSchema
    };

    public void ConfigureDefinitions(BusinessDefinitions definitions)
    {
        definitions.Add(Lookup);
        definitions.Add(Advisor);
        definitions.Add(OrderTool);
        foreach (var connector in OrderConnectorDefinitions.All) definitions.Add(connector);
        definitions.Add(new WorkflowBuilder("refund-dynamic", 1, OrderInput, "lookup")
            .Budget(1, 1m)
            .Activity("lookup", Lookup.Reference, "input", "advice")
            .Agent("advice", Advisor.Reference, "lookup", "route")
            .Switch("route", "advice", "decision", "review",
                new() { Value = "eligible", Target = "eligible" },
                new() { Value = "ineligible", Target = "ineligible" })
            .End("eligible", "advice", "eligible")
            .End("ineligible", "advice", "ineligible")
            .End("review", "advice", "requires-review")
            .Build());
    }

    public void ConfigureServices(IServiceCollection services) =>
        services.AddBusinessActivity<LookupOrderActivity, OrderLookupInput, OrderLookupOutput>(Lookup);
}
