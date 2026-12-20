using WionAgent.BuildingBlocks.Domain;
namespace WionAgent.Runtime.Abstractions.Execution;

/// <summary>Default local provider profile and execution topology; never an executable workflow definition.</summary>
public static class DefaultExecutionProfile
{
    public static readonly ProjectScope Project = new(
        Guid.Parse("10000000-0000-4000-8000-000000000001"), Guid.Parse("10000000-0000-4000-8000-000000000002"));
    public static readonly Guid Deployment = Guid.Parse("21000000-0000-4000-8000-000000000001");
    public static readonly Guid Tool = Guid.Parse("30000000-0000-4000-8000-000000000001");
    public static readonly Guid Agent = Guid.Parse("40000000-0000-4000-8000-000000000001");
    public static readonly Guid Model = Guid.Parse("50000000-0000-4000-8000-000000000001");
    public static readonly Guid Price = Guid.Parse("60000000-0000-4000-8000-000000000001");
    public const string ProviderName = "mock";
    public const string ModelName = "refund-advice-v1";
    public const string WorkflowQueue = "wionagent.workflow.v3";
    public const string ToolQueue = "wionagent.tool.v3";
    public const string AgentQueue = "wionagent.agent.v3";
    public const int OutputTokens = 128;
    // Simulated price: reserve 512 * .00001 + 128 * .00002 = .00768 USD.
    public static ModelCostQuote Quote => new(Price, 512, OutputTokens, 0.00001m, 0.00002m);
    public const string InitialJson = """{"orderId":"ORD-1001"}""";
    public const string OrderJson = """{"orderId":"ORD-1001","status":"delivered","refundable":true}""";
    public const string AdviceJson = """{"decision":"eligible","reason":"Delivered order is marked refundable; human review is still required."}""";
    public const string InputSchema = """{"type":"object","required":["orderId","status","refundable"],"properties":{"orderId":{"type":"string"},"status":{"type":"string"},"refundable":{"type":"boolean"}},"additionalProperties":false}""";
    public const string OutputSchema = """{"type":"object","required":["decision","reason"],"properties":{"decision":{"type":"string","enum":["eligible","ineligible","review"]},"reason":{"type":"string"}},"additionalProperties":false}""";
    public const string Instruction = "Recommend refund eligibility using only the provided order facts. Never issue a refund; require human review.";
    // Includes the literal immutable fixture, schemas, instruction and billable route.
    public static string ManifestDigest => JsonPayload.Reference(Deployment,
        System.Text.Json.JsonSerializer.Serialize(new
        {
            Deployment,
            Tool,
            Agent,
            Model,
            Price,
            Instruction,
            InputSchema,
            OutputSchema,
            InitialJson,
            OrderJson,
            AdviceJson,
            ProviderName,
            ModelName,
            Quote
        })).Sha256;
    public static readonly Guid RealDeployment = Guid.Parse("21000000-0000-4000-8000-000000000002");
    public static readonly Guid RealModel = Guid.Parse("50000000-0000-4000-8000-000000000002");
    public static readonly Guid RealPrice = Guid.Parse("60000000-0000-4000-8000-000000000002");
    public const string RealModelName = "gpt-5.4-mini-2026-03-17";
    public const int RealOutputTokens = 512;
    public static readonly Guid Policy = Guid.Parse("70000000-0000-4000-8000-000000000001");
    public static string Queue(ProjectScope scope, string queue) => scope == Project ? queue : $"{queue}.{scope.OrganizationId:N}.{scope.ProjectId:N}";
    public static string WorkflowId(Guid run) => WorkflowId(Project, run);
    public static string WorkflowId(ProjectScope project, Guid run) =>
        $"wionagent/{project.OrganizationId:N}/{project.ProjectId:N}/{run:N}";
}
