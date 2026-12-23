using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Xunit;
using Xunit.Abstractions;

namespace WionAgent.ControlPlane.ArchitectureTests;

public sealed class ControlPlaneStyleTests(ITestOutputHelper output)
{
    [Fact]
    [Trait("Phase", "P1")]
    public void Inspect_RepositorySource_DoesNotAddBlockingViolations()
    {
        var root = StyleSource.Root;
        var control = Path.Combine(root, "src/ControlPlane");
        var api = StyleSource.Sources(Path.Combine(control, "ControlPlane.Host")).ToArray();
        var featureSources = Directory.EnumerateFiles(Path.Combine(control, "Modules"),
                "*.Features.csproj", SearchOption.AllDirectories)
            .ToDictionary(
                project => Path.GetFileNameWithoutExtension(project),
                project => StyleSource.Sources(Path.GetDirectoryName(project)!).ToArray());
        var remaining = StyleSource.Sources(Path.Combine(root, "src/ControlPlane"))
            .Except(api.Concat(featureSources.Values.SelectMany(sources => sources)), StringComparer.Ordinal);
        string[] persistence =
        [
            "src/Persistence/Persistence.PostgreSql/Configurations/ControlMappings.cs",
            "src/Persistence/Persistence.PostgreSql/Entities/ControlRows.cs",
            "src/Persistence/Persistence.PostgreSql/Reads/ControlReadDbContext.cs",
            "src/Persistence/Persistence.PostgreSql/Writes/ControlWriteDbContext.cs",
            "src/Persistence/tests/PlatformTestPostgres.cs"
        ];
        Assert.NotEmpty(api);

        var apiCompilation = StyleSource.Compile(api.Select(Parse), OutputKind.ConsoleApplication);
        var inspected = InspectCompilation(apiCompilation)
            .Concat(featureSources.SelectMany(feature =>
                InspectCompilation(StyleSource.Compile(feature.Value.Select(Parse), assemblyName: feature.Key))))
            .Concat(remaining.Concat(persistence.Select(relative => Path.Combine(root, relative)))
                .Concat(StyleSource.Sources(Path.Combine(root, "src/Persistence/tests"))
                    .Where(path => Path.GetFileName(path).StartsWith("P1", StringComparison.Ordinal)))
                .Select(Parse)
                .SelectMany(tree => new ControlPlaneStyleInspector(tree).Inspect()))
            .ToArray();
        var blocking = inspected.Where(finding => !finding.Review)
            .GroupBy(finding => BaselineKey(root, finding))
            .ToArray();
        var baselinePath = Path.Combine(root,
            "src/ControlPlane/Tests/WionAgent.ControlPlane.ArchitectureTests/StyleBaseline.txt");
        var expected = File.ReadLines(baselinePath)
            .Select(line => line.Split('|'))
            .ToDictionary(
                parts => string.Join('|', parts[..^1]),
                parts => int.Parse(parts[^1]),
                StringComparer.Ordinal);
        var added = blocking.SelectMany(group => group.Skip(expected.GetValueOrDefault(group.Key))).ToArray();
        var featureCount = featureSources.Values.Sum(sources => sources.Length);
        output.WriteLine($"Scanned {api.Length} API and {featureCount} module files semantically.");
        output.WriteLine($"{blocking.Sum(group => group.Count())} blocking findings.");
        foreach (var review in inspected.Where(finding => finding.Review))
        {
            output.WriteLine(review.ToString());
        }

        Assert.True(added.Length == 0, string.Join("\n", added.Select(finding => finding.ToString())));

        SyntaxTree Parse(string path) =>
            StyleSource.Parse(Path.GetRelativePath(root, path).Replace('\\', '/'), File.ReadAllText(path));
    }

    private static IEnumerable<StyleFinding> InspectCompilation(Compilation compilation)
    {
        var errors = compilation.GetDiagnostics()
            .Where(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)
            .ToArray();
        Assert.True(errors.Length == 0, string.Join("\n", errors.AsEnumerable()));

        return compilation.SyntaxTrees.Where(tree => tree.FilePath != "ImplicitUsings.g.cs").SelectMany(tree =>
            new ControlPlaneStyleInspector(tree, compilation.GetSemanticModel(tree)).Inspect());
    }

    private static string BaselineKey(
        string root,
        StyleFinding finding)
    {
        var line = File.ReadLines(Path.Combine(root, finding.Path)).ElementAtOrDefault(finding.Line - 1) ?? "";
        var input = $"{finding.Id}\n{finding.Expected}\n{finding.Actual}\n{line}";
        var signature = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(input)))[..20];
        return $"{finding.Path}|{finding.Id}|{signature}";
    }
}
