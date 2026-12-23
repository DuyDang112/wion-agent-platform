using Microsoft.Extensions.DependencyInjection;
using WionAgent.Business.Sdk;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Business.OrderManagement;

public sealed class OrderManagementModule : IBusinessModule
{
    public const string OrderInput = """
        {"type":"object","required":["orderId"],"properties":{"orderId":{"type":"string"}},"additionalProperties":false}
        """;

    public const string OrderOutput =
        """{"type":"object","required":["orderId","status","refundable"],"properties":{"orderId":{"type":"string"},"status":{"type":"string"},"refundable":{"type":"boolean"}},"additionalProperties":false}""";

    public static CapabilityDefinition Lookup => new()
    {
        Name = "orders.lookup",
        Kind = "activity",
        HandlerKey = "orders.lookup.v1",
        InputSchema = OrderInput,
        OutputSchema = OrderOutput
    };

    public static CapabilityDefinition Advisor => new()
    {
        Name = "orders.refund-advisor",
        Kind = "agent",
        Instruction = "Recommend refund eligibility using only the provided order facts. Never issue a refund; require human review.",
        InputSchema = OrderOutput,
        OutputSchema = """{"type":"object","required":["decision","reason"],"properties":{"decision":{"type":"string","enum":["eligible","ineligible","review"]},"reason":{"type":"string"}},"additionalProperties":false}"""
    };

    public void ConfigureDefinitions(BusinessDefinitions definitions)
    {
        definitions.Add(Lookup);
        definitions.Add(Advisor);
        foreach (var connector in OrderConnectorDefinitions.All)
            definitions.Add(connector);
        definitions.Add(new WorkflowBuilder("refund-dynamic", 5, OrderInput, "lookup")
            .Budget(1, 1m)
            .Task("lookup", Lookup.Reference, "input", "advice")
            .Agent("advice", Advisor.Reference, "lookup", "route")
            .Switch("route", "advice", "decision", "review",
                new()
                {
                    Value = "eligible",
                    Target = "eligible"
                },
                new()
                {
                    Value = "ineligible",
                    Target = "ineligible"
                })
            .End("eligible", "advice", "eligible")
            .End("ineligible", "advice", "ineligible")
            .End("review", "advice", "requires-review")
            .Build());
    }

    public void ConfigureServices(IServiceCollection services) =>
        services.AddBusinessActivity<LookupOrderActivity, OrderLookupInput, OrderLookupOutput>(Lookup);
}
