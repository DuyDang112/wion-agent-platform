using WionAgent.Workflow.Definitions;
using Xunit;

namespace WionAgent.Workflow.UnitTests.Compiler;

public sealed class McpPinTests
{
    [Fact]
    public void SchemaVerificationChangesThePinAndKeepsLegacyToolContentReadable()
    {
        var original = new CapabilityDefinition
        {
            Name = "erp-lookup", Version = 1, Kind = "tool", ReadOnly = true,
            HandlerKey = McpToolBinding.Handler + "." + Guid.NewGuid().ToString("N"),
            Mcp = new(Guid.NewGuid(), "bearer")
        };
        var content = DefinitionContent.Encode(original);
        Assert.DoesNotContain(nameof(McpToolBinding.VerifyRemoteSchema), content);
        var restored = System.Text.Json.JsonSerializer.Deserialize<CapabilityDefinition>(content);
        Assert.Equal(DefinitionContent.Pin(original), DefinitionContent.Pin(restored!));
        var synchronized = original with { Mcp = original.Mcp! with { VerifyRemoteSchema = true } };
        Assert.NotEqual(DefinitionContent.Pin(original), DefinitionContent.Pin(synchronized));
    }
}
