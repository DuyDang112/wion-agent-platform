using System.Xml.Linq;
using Xunit;

namespace WionAgent.ControlPlane.ArchitectureTests;

public sealed class ModuleArchitectureTests
{
    private const string Control = "src/ControlPlane/";

    private const string Modules = Control + "Modules/";

    private static readonly string[] Names = ["Definitions", "Resources", "Governance", "Deployment"];

    private static readonly string[] Layers = ["Domain", "Features", "Infrastructure"];

    [Fact]
    [Trait("Phase", "P2")]
    public void References_ModuleInternals_RejectsCrossModuleAccess()
    {
        var root = StyleSource.Root;
        var moduleFiles = Directory.EnumerateFiles(Path.Combine(root, Modules), "*.csproj", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .ToArray();
        Assert.Equal(12, moduleFiles.Length);

        var graph = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var name in Names)
        {
            foreach (var layer in Layers)
            {
                var file = Assert.Single(moduleFiles, file =>
                    file.StartsWith($"{Modules}{name}/{name}.{layer}/", StringComparison.Ordinal));
                var project = XDocument.Load(Path.Combine(root, file));
                Assert.Empty(project.Descendants("InternalsVisibleTo"));

                var references = ReadReferences(root, file, project);
                graph.Add(file, references);
                Assert.All(references, reference =>
                    Assert.True(Allows(name, layer, reference), $"{file} -> {reference}"));
            }
        }

        var contracts = Control + "ControlPlane.Contracts/WionAgent.ControlPlane.Contracts.csproj";
        var contractsProject = XDocument.Load(Path.Combine(root, contracts));
        Assert.Equal(new[]
        {
            "src/BuildingBlocks/Domain/WionAgent.BuildingBlocks.Domain.csproj",
            "src/Workflow/Workflow.Definitions/WionAgent.Workflow.Definitions.csproj"
        }, ReadReferences(root, contracts, contractsProject).Order(StringComparer.Ordinal));
        Assert.Empty(contractsProject.Descendants("PackageReference"));
        Assert.Empty(contractsProject.Descendants("FrameworkReference"));

        var host = Control + "ControlPlane.Host/WionAgent.ControlPlane.Host.csproj";
        var hostReferences = ReadReferences(root, host, XDocument.Load(Path.Combine(root, host)));
        var hostModules = hostReferences.Where(path => path.StartsWith(Modules, StringComparison.Ordinal)).ToArray();
        Assert.Equal(Names.Order(StringComparer.Ordinal), hostModules
            .Select(path => path.Split('/')[3]).Order(StringComparer.Ordinal));
        Assert.All(hostModules,
            reference => Assert.Contains(".Features/", reference, StringComparison.Ordinal));
        Assert.False(ContainsCycle(graph));
    }

    [Theory]
    [Trait("Phase", "P2")]
    [InlineData("Domain", "src/BuildingBlocks/Domain/Domain.csproj", true)]
    [InlineData("Domain", "src/Persistence/Persistence.PostgreSql/Data.csproj", false)]
    [InlineData("Infrastructure", Modules + "Definitions/Definitions.Domain/Domain.csproj", true)]
    [InlineData("Infrastructure", Modules + "Definitions/Definitions.Features/Features.csproj", false)]
    [InlineData("Infrastructure", "src/Persistence/Database.Migrations/Database.Migrations.csproj", false)]
    [InlineData("Features", Modules + "Governance/Governance.Infrastructure/Infrastructure.csproj", false)]
    [InlineData("Features", Control + "ControlPlane.Host/ControlPlane.Host.csproj", false)]
    public void References_ValidatesAllowedDependencyEdges(
        string layer,
        string reference,
        bool allowed) => Assert.Equal(allowed, Allows("Definitions", layer, reference));

    [Fact]
    [Trait("Phase", "P4")]
    public void References_ResourcesRuntimeAdapter_StaysInInfrastructure()
    {
        const string path = "src/ExecutionPlane/Runtime.Infrastructure/WionAgent.Runtime.Infrastructure.csproj";
        Assert.True(Allows("Resources", "Infrastructure", path));
        Assert.False(Allows("Resources", "Features", path));
        Assert.False(Allows("Resources", "Domain", path));
    }

    [Fact]
    [Trait("Phase", "P5")]
    public void References_GovernanceRuntimeAdapter_StaysInInfrastructure()
    {
        const string path = "src/ExecutionPlane/Runtime.Infrastructure/WionAgent.Runtime.Infrastructure.csproj";
        Assert.True(Allows("Governance", "Infrastructure", path));
        Assert.False(Allows("Governance", "Features", path));
        Assert.False(Allows("Governance", "Domain", path));
    }

    [Fact]
    [Trait("Phase", "P6")]
    public void References_DeploymentRuntimeAdapter_StaysInInfrastructure()
    {
        const string path = "src/ExecutionPlane/Runtime.Infrastructure/WionAgent.Runtime.Infrastructure.csproj";
        Assert.True(Allows("Deployment", "Infrastructure", path));
        Assert.False(Allows("Deployment", "Features", path));
        Assert.False(Allows("Deployment", "Domain", path));
    }

    [Theory]
    [Trait("Phase", "P2")]
    [InlineData(false)]
    [InlineData(true)]
    public void References_RejectsProjectCycles(bool cycle)
    {
        var graph = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["Features"] = ["Infrastructure"],
            ["Infrastructure"] = cycle ? ["Features"] : ["Domain"],
            ["Domain"] = []
        };

        Assert.Equal(cycle, ContainsCycle(graph));
    }

    private static string[] ReadReferences(
        string root,
        string file,
        XDocument project)
    {
        var directory = Path.GetDirectoryName(Path.Combine(root, file))!;
        return project.Descendants("ProjectReference")
            .Select(node => node.Attribute("Include")!.Value.Replace('\\', '/'))
            .Select(reference => Path.GetRelativePath(root, Path.GetFullPath(reference, directory)).Replace('\\', '/'))
            .ToArray();
    }

    private static bool Allows(
        string name,
        string layer,
        string reference)
    {
        var pure = reference.StartsWith("src/BuildingBlocks/Domain/", StringComparison.Ordinal);
        var sharedData = reference.StartsWith("src/Persistence/Persistence.PostgreSql/", StringComparison.Ordinal);
        var contract = reference.StartsWith(Control + "ControlPlane.Contracts/", StringComparison.Ordinal);
        var ownDomain = reference.StartsWith($"{Modules}{name}/{name}.Domain/", StringComparison.Ordinal);
        var ownInfrastructure = reference.StartsWith(
            $"{Modules}{name}/{name}.Infrastructure/", StringComparison.Ordinal);
        var application = reference.StartsWith("src/BuildingBlocks/Application/", StringComparison.Ordinal);
        var endpointSupport = reference.StartsWith("src/BuildingBlocks/Infrastructure/", StringComparison.Ordinal);

        var definitions = name == "Definitions" &&
            reference == "src/Workflow/Workflow.Definitions/WionAgent.Workflow.Definitions.csproj";
        var serialization = name == "Definitions" &&
            reference == "src/Workflow/Workflow.Serialization/WionAgent.Workflow.Serialization.csproj";
        var businessCatalog = name == "Definitions" &&
            reference == "modules/Business.OrderManagement/WionAgent.Business.OrderManagement.csproj";

        var resourceWorkflowSerialization = name == "Resources" &&
            reference == "src/Workflow/Workflow.Serialization/WionAgent.Workflow.Serialization.csproj";
        var runtimePrimitives = name is "Resources" or "Governance" or "Deployment" &&
            reference == "src/ExecutionPlane/Runtime.Infrastructure/WionAgent.Runtime.Infrastructure.csproj";

        return layer switch
        {
            "Domain" => pure || definitions,
            "Infrastructure" => ownDomain || contract || sharedData || pure || serialization ||
                businessCatalog || runtimePrimitives,
            "Features" => ownDomain || ownInfrastructure || contract || sharedData || pure || application ||
                endpointSupport || serialization || resourceWorkflowSerialization,
            _ => false
        };
    }

    private static bool ContainsCycle(IReadOnlyDictionary<string, string[]> graph)
    {
        var visiting = new HashSet<string>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        return graph.Keys.Any(Visit);

        bool Visit(string project)
        {
            if (visited.Contains(project) || !graph.TryGetValue(project, out var references))
            {
                return false;
            }

            if (!visiting.Add(project) || references.Any(Visit))
            {
                return true;
            }

            visiting.Remove(project);
            visited.Add(project);
            return false;
        }
    }
}
