using Microsoft.CodeAnalysis;
using Xunit;

namespace WionAgent.ControlPlane.ArchitectureTests;

public sealed class ReferenceSliceStyleTests
{
    [Theory]
    [Trait("Phase", "P1")]
    [InlineData("UpdateAgentDraft", true, false)]
    [InlineData("GetAgentDraft", false, false)]
    [InlineData("UpdateAgentDraft", true, true)]
    public void Inspect_ReferenceSlices_ReturnsNoViolations(
        string name,
        bool command,
        bool invalid)
    {
        var body = command ? "draft.Name = name;" : "return draft.Name;";
        var result = command ? "void" : "string";
        var source = $$"""
            using WionAgent.Persistence.PostgreSql.Entities;

            namespace WionAgent.ControlPlane.ArchitectureTests.Samples;

            internal interface I{{name}}Handler : IHandler
            {
                {{result}} Handle(
                    DraftsRow draft,
                    string name);
            }

            internal sealed class {{name}}Handler : I{{name}}Handler
            {
                public {{result}} Handle(
                    DraftsRow draft,
                    string name)
                {
                    {{body}}
                }
            }

            """;
        var path = $"src/ControlPlane/Modules/Definitions/Features/Drafts/{name}/{name}.Handler.cs";
        var input = invalid ? source.Replace($"I{name}Handler", "IWrongHandler", StringComparison.Ordinal) : source;
        var tree = StyleSource.Parse(path, input);
        var marker = StyleSource.Parse("IHandler.cs", """
            namespace WionAgent.ControlPlane.ArchitectureTests.Samples;

            internal interface IHandler
            {
            }
            """);
        var compilation = StyleSource.Compile([tree, marker]);
        Assert.DoesNotContain(compilation.GetDiagnostics(), item => item.Severity == DiagnosticSeverity.Error);
        var findings = new ControlPlaneStyleInspector(tree, compilation.GetSemanticModel(tree)).Inspect();
        Assert.Equal(invalid ? new[] { "F06" } : [], findings.Select(finding => finding.Id));
    }
}
