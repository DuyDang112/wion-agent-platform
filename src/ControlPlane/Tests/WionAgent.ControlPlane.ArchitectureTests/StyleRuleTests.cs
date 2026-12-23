using Xunit;

namespace WionAgent.ControlPlane.ArchitectureTests;

public sealed class StyleRuleTests
{
    private const string HandlerPath = "src/Features/Drafts/SaveDraft/SaveDraft.Handler.cs";

    private const string Handler = """
        internal interface ISaveDraftHandler : IHandler
        {
        }

        internal sealed class SaveDraftHandler : ISaveDraftHandler
        {
        }
        """;

    [Theory]
    [Trait("Phase", "P1")]
    [InlineData("/// <summary>Description.</summary>\n", true)]
    [InlineData("/// <summary> Description.\n/// </summary>\n", true)]
    [InlineData("/// <summary>\n/// Description. </summary>\n", true)]
    [InlineData("/// <summary>\n/// Description.\n/// </summary>\n", false)]
    public void Inspect_SummaryLayout_EnforcesSeparateLines(
        string xml,
        bool violation) =>
        Assert.Equal(violation, HasRule("F01", xml + "public class Sample\n{\n}\n"));

    [Theory]
    [Trait("Phase", "P1")]
    [InlineData("    //", "", 100, false)]
    [InlineData("    //", "", 101, true)]
    [InlineData("/// ", "", 101, true)]
    [InlineData("/* ", " */", 101, true)]
    [InlineData("int count; // ", "", 101, true)]
    public void Inspect_LongComment_ReportsLineAndColumn(
        string start,
        string end,
        int width,
        bool violation)
    {
        var source = start + new string('x', width - start.Length - end.Length) + end + "\n";
        var findings = Inspect(source).Where(item => item.Id == "F02").ToArray();
        Assert.Equal(violation, findings.Length == 1);
        if (violation)
        {
            Assert.Equal((1, 101), (findings[0].Line, findings[0].Column));
        }
    }

    [Theory]
    [Trait("Phase", "P1")]
    [InlineData("if (flag) return;", true)]
    [InlineData("if (flag) { return; }", true)]
    [InlineData("if (flag)\n{\n    return;\n}", false)]
    public void Inspect_UnbracedGuard_ReportsViolation(
        string body,
        bool violation) => Assert.Equal(violation, HasRule("F03", Method(body)));

    [Theory]
    [Trait("Phase", "P1")]
    [InlineData("if (flag)\n{\n    return;\n}\nNext();", true)]
    [InlineData("if (flag)\n{\n    return;\n}\n\nNext();", false)]
    [InlineData("if (flag)\n{\n    return;\n}\nelse\n{\n    Next();\n}", false)]
    [InlineData("try\n{\n    return;\n}\ncatch\n{\n    Next();\n}", false)]
    public void Inspect_MissingBlankAfterGuard_ReportsViolation(
        string body,
        bool violation) => Assert.Equal(violation, HasRule("F04", Method(body)));

    [Theory]
    [Trait("Phase", "P1")]
    [InlineData("class Demo(int a, int b)\n{\n}\n", true)]
    [InlineData("record Demo(int A, int B);\n", true)]
    [InlineData("interface Demo\n{\n    void M(int a, int b);\n}\n", true)]
    [InlineData("class Demo\n{\n    void M(\n        int a, int b)\n    {\n    }\n}\n", true)]
    [InlineData("class Demo\n{\n    Demo(int a, int b)\n    {\n    }\n}\n", true)]
    [InlineData("record Demo(\n    int A,\n    int B);\n", false)]
    public void Inspect_MultipleParametersOnOneLine_ReportsViolation(
        string source,
        bool violation) => Assert.Equal(violation, HasRule("F05", source));

    [Theory]
    [Trait("Phase", "P1")]
    [InlineData(HandlerPath, "SaveDraftHandler", false)]
    [InlineData(HandlerPath, "WrongHandler", true)]
    [InlineData("src/Features/Drafts/Wrong/SaveDraft.Handler.cs", "SaveDraftHandler", true)]
    public void Inspect_HandlerNameMismatch_ReportsViolation(
        string path,
        string handler,
        bool violation)
    {
        var source = Handler.Replace("class SaveDraftHandler", $"class {handler}", StringComparison.Ordinal) + "\n";
        Assert.Equal(violation, Inspect(source, path).Any(item => item.Id == "F06"));
    }

    [Theory]
    [Trait("Phase", "P1")]
    [InlineData("\tclass Demo\n{\n}\n", true)]
    [InlineData("class Demo \n{\n}\n", true)]
    [InlineData("class Demo\n{\n}", true)]
    [InlineData("class Demo\n{\n}\n", false)]
    public void Inspect_TabOrTrailingSpace_ReportsViolation(
        string source,
        bool violation) => Assert.Equal(violation, HasRule("F07", source));

    [Theory]
    [Trait("Phase", "P1")]
    [InlineData("", false)]
    [InlineData("\n\ninternal sealed class OtherHandler\n{\n}", true)]
    public void Inspect_TwoIndependentHandlers_ReportsViolation(
        string suffix,
        bool violation) =>
        Assert.Equal(violation, Inspect(Handler + suffix + "\n", HandlerPath).Any(item => item.Id == "F08"));

    [Fact]
    [Trait("Phase", "P1")]
    public void Inspect_UrlInsideString_DoesNotReportComment()
    {
        var source = "class Demo\n{\n    string Address = \"https://example.invalid/" + new string('x', 100) +
            "\";\n\n    string Sql = \"\"\"https://example.invalid/" + new string('y', 100) + "\"\"\";\n}\n";
        Assert.DoesNotContain(Inspect(source), item => item.Id == "F02" || item.Id == "F11");
        Assert.Contains(Inspect("// https://example.invalid/" + new string('x', 100) + "\n"),
            item => item.Id == "F02");
    }

    [Theory]
    [Trait("Phase", "P1")]
    [InlineData(120, false)]
    [InlineData(121, true)]
    public void Inspect_LongCodeLine_EnforcesLimit(
        int width,
        bool violation) => Assert.Equal(violation, HasRule("F11", $"class {new string('X', width - 6)}\n{{\n}}\n"));

    [Theory]
    [Trait("Phase", "P1")]
    [InlineData(30, false)]
    [InlineData(201, true)]
    public void Inspect_LargeHandler_ProducesReviewWarning(
        int many,
        bool review)
    {
        var source = "class Demo\n{\n" + string.Join("\n\n", Enumerable.Range(1, many)
            .Select(index => $"    int field{index};")) + "\n}\n";
        var findings = Inspect(source);
        Assert.Equal(review, findings.Any(item => item.Id == "F12" && item.Review));
        Assert.DoesNotContain(findings, item => !item.Review);
    }

    [Theory]
    [Trait("Phase", "P1")]
    [InlineData("\n", true)]
    [InlineData("\n\n", false)]
    [InlineData("\n\n\n", true)]
    public void Inspect_AdjacentMembersWithoutBlankLine_ReportsViolation(
        string separator,
        bool violation)
    {
        var source = "class Demo\n{\n    int first;" + separator +
            "    /// <summary>\n    /// Example.\n    /// </summary>\n    [Attribute]\n    int second;\n}\n";
        Assert.Equal(violation, HasRule("F13", source));
    }

    [Theory]
    [Trait("Phase", "P1")]
    [InlineData("src/Features/Drafts/Raw.cs", "new Npgsql.NpgsqlCommand()", true)]
    [InlineData("src/Features/Drafts/Raw.cs", "db.Database.ExecuteSqlRaw(\"SELECT 1\")", true)]
    [InlineData("src/Features/Drafts/Raw.cs", "db.Set<Demo>().FromSqlRaw(\"SELECT 1\")", true)]
    [InlineData("src/Features/Drafts/Raw.cs", "db.Set<Demo>().AsNoTracking()", false)]
    [InlineData("src/Infrastructure/Raw.cs", "new Npgsql.NpgsqlCommand()", false)]
    public void Inspect_RawSqlInFeature_ReportsViolation(
        string path,
        string expression,
        bool violation)
    {
        var tree = StyleSource.Parse(path, "using Microsoft.EntityFrameworkCore;\n" +
            $"sealed class Demo\n{{\n    object Read(DbContext db) => {expression};\n}}\n");
        var model = StyleSource.Compile([tree]).GetSemanticModel(tree);
        var findings = new ControlPlaneStyleInspector(tree, model).Inspect();
        Assert.Equal(violation, findings.Any(item => item.Id == "F14"));
    }

    private static string Method(string body) => $"class Demo\n{{\nvoid M(bool flag)\n{{\n{body}\n}}\n}}\n";

    private static bool HasRule(
        string rule,
        string source) => Inspect(source).Any(item => item.Id == rule);

    private static IReadOnlyList<StyleFinding> Inspect(
        string source,
        string path = "Sample.cs") => new ControlPlaneStyleInspector(StyleSource.Parse(path, source)).Inspect();
}
