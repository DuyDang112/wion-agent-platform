using System.Xml.Linq;
using NetArchTest.Rules;
using System.Reflection;
using WionAgent.Persistence.PostgreSql;
using Xunit;

namespace WionAgent.ControlPlane.ArchitectureTests;

public sealed class PlaneArchitectureTests
{
    [Fact]
    [Trait("Phase", "P1")]
    public void Assemblies_ControlApiAndSharedData_RespectOneWayDependencies()
    {
        var api = Types.InAssembly(Assembly.Load("WionAgent.ControlPlane.Host"));
        Assert.True(api.ShouldNot().HaveDependencyOnAny(
            "WionAgent.Database.Migrations",
            "WionAgent.Platform.Provisioning",
            "WionAgent.Runtime.Temporal",
            "Npgsql.NpgsqlCommand",
            "Npgsql.NpgsqlConnection",
            "Microsoft.EntityFrameworkCore",
            "WionAgent.Execution.Agent.Worker",
            "WionAgent.Execution.Task.Worker").GetResult().IsSuccessful);

        var data = Types.InAssembly(typeof(PlatformModel).Assembly);
        Assert.True(data.ShouldNot().HaveDependencyOnAny(
            "WionAgent.ControlPlane",
            "WionAgent.Database.Migrations",
            "WionAgent.Runtime",
            "WionAgent.Execution").GetResult().IsSuccessful);
    }

    [Fact]
    [Trait("Phase", "P1")]
    public void ProjectReferences_ProductionGraphPreservesMigrationAndPlaneOwnership()
    {
        var root = StyleSource.Root;
        var projects = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.csproj", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(root, file).Replace('\\', '/'))
            .Where(file => !file.Contains("/tests/", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.Contains(projects, file =>
            file.StartsWith("src/ControlPlane/ControlPlane.Host/", StringComparison.Ordinal));
        Assert.Contains(projects, file => file.StartsWith("src/ExecutionPlane/Workers/", StringComparison.Ordinal));
        var migrators = projects.Where(file => file.EndsWith(".Database.Migrations.csproj", StringComparison.Ordinal));
        Assert.StartsWith("src/Persistence/Database.Migrations/", Assert.Single(migrators));

        foreach (var file in projects)
        {
            var references = ReadReferences(root, file);
            Assert.DoesNotContain(references, reference =>
                reference.StartsWith("src/Persistence/Database.Migrations/", StringComparison.Ordinal));
            Assert.DoesNotContain(references, reference =>
                reference.StartsWith("deploy/Platform.Provisioning/", StringComparison.Ordinal));
            if (file.StartsWith("src/ExecutionPlane/", StringComparison.Ordinal) ||
                file.StartsWith("src/Persistence/", StringComparison.Ordinal))
            {
                Assert.DoesNotContain(references, reference =>
                    reference.StartsWith("src/ControlPlane/", StringComparison.Ordinal));
            }

            if (file.StartsWith("src/Persistence/Persistence.PostgreSql/", StringComparison.Ordinal))
            {
                Assert.DoesNotContain(references, reference =>
                    reference.StartsWith("src/ExecutionPlane/", StringComparison.Ordinal));
            }
        }
    }

    private static string[] ReadReferences(
        string root,
        string file)
    {
        var directory = Path.GetDirectoryName(Path.Combine(root, file))!;
        return XDocument.Load(Path.Combine(root, file)).Descendants("ProjectReference")
            .Select(element => element.Attribute("Include")!.Value.Replace('\\', '/'))
            .Select(reference => Path.GetRelativePath(root, Path.GetFullPath(reference, directory)).Replace('\\', '/'))
            .ToArray();
    }
}
