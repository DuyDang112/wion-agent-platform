using System.Text.Json;
using Xunit;

namespace WionAgent.Runtime.UnitTests.Architecture;

public sealed class GatewayDependencyTests
{
    [Theory]
    [InlineData("Core")]
    [InlineData("Models")]
    [InlineData("Tools")]
    public void RuntimeModuleDependsOnlyOnContractsAndFrameworkNeutralLibraries(string module)
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "WionAgent.sln")))
        {
            root = root.Parent;
        }

        Assert.NotNull(root);
        using var assets = JsonDocument.Parse(File.ReadAllText(Path.Combine(
            root.FullName,
            "src",
            "ExecutionPlane",
            $"Runtime.{module}",
            "obj",
            "project.assets.json")));

        string[] allowed =
        [
            "WionAgent.BuildingBlocks.Application",
            "WionAgent.BuildingBlocks.Domain",
            "WionAgent.Runtime.Abstractions",
            "WionAgent.Workflow.Definitions",
            "Microsoft.Extensions.DependencyInjection.Abstractions",
            "Microsoft.Extensions.Logging.Abstractions"
        ];
        Assert.All(assets.RootElement.GetProperty("libraries").EnumerateObject(), library =>
            Assert.Contains(library.Name.Split('/')[0], allowed));

        var frameworks = assets.RootElement.GetProperty("project").GetProperty("frameworks");
        foreach (var framework in frameworks.EnumerateObject())
        {
            if (framework.Value.TryGetProperty("frameworkReferences", out var references))
            {
                Assert.All(references.EnumerateObject(), reference =>
                    Assert.Equal("Microsoft.NETCore.App", reference.Name));
            }
        }
    }
}
