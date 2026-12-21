using System.Security.Claims;
using System.Text.Json;
using ModelContextProtocol.Server;

namespace WionAgent.Examples.ERP.McpServer.Api;

internal static class ErpTools
{
    private static long lookups;
    internal static long LookupCount => Interlocked.Read(ref lookups);
    public const string InputSchema = """{"type":"object","properties":{"orderId":{"type":"string"}},"required":["orderId"],"additionalProperties":false}""";
    public const string OutputSchema = """{"type":"object","properties":{"orderId":{"type":"string"},"status":{"type":"string"},"organization":{"type":"string"},"project":{"type":"string"}},"required":["orderId","status","organization","project"],"additionalProperties":false}""";

    internal static McpServerTool Create(IHttpContextAccessor accessor)
    {
        Order LookupForRequest(string orderId) => Lookup(orderId, accessor);
        var tool = McpServerTool.Create(LookupForRequest, new McpServerToolCreateOptions
        {
            Name = "lookup_order", Description = "Look up a synthetic ERP order for the authenticated project.",
            ReadOnly = true, UseStructuredContent = true, OutputSchema = Parse(OutputSchema)
        });
        tool.ProtocolTool.InputSchema = Parse(InputSchema);
        return tool;
    }

    private static JsonElement Parse(string json) => JsonSerializer.Deserialize<JsonElement>(json);

    private static Order Lookup(string orderId, IHttpContextAccessor accessor)
    {
        if (orderId is not { Length: >= 1 and <= 64 } || !orderId.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            throw new ArgumentException("Invalid order identifier.");
        var principal = accessor.HttpContext?.User ?? throw new InvalidOperationException("ERP identity required.");
        Interlocked.Increment(ref lookups);
        return new(orderId, "confirmed", principal.FindFirstValue("org")!, principal.FindFirstValue("project")!);
    }

    private sealed record Order(string orderId, string status, string organization, string project);
}
