using Xunit;

namespace WionAgent.Runtime.UnitTests.Architecture;

public sealed class ExecutionPlaneSourceLayoutTests
{
    [Theory]
    [InlineData("Runtime.Abstractions/Execution/BoundActivityContext.cs")]
    [InlineData("Runtime.Core/Execution/StepExecutionPipeline.cs")]
    [InlineData("Runtime.Infrastructure/Execution/Agents/PinnedAgentExecutionReader.cs")]
    [InlineData("Runtime.Infrastructure/Execution/DynamicStepJournal.cs")]
    [InlineData("Runtime.Infrastructure/ToolCalls/ToolCallStore.cs")]
    [InlineData("Runtime.MAF/Runtime/MafAgentRuntime.cs")]
    [InlineData("Runtime.Models/Gateway/ModelGateway.cs")]
    [InlineData("Runtime.Models/Providers/IModelProvider.cs")]
    [InlineData("Runtime.Tasks/Connectors/GovernedToolTaskExecutor.cs")]
    [InlineData("Runtime.Temporal/Workflows/DynamicWorkflow.cs")]
    [InlineData("Runtime.Tools/Gateway/ToolInvoker.cs")]
    [InlineData("Workers/Execution.Task.Worker/Activities/DynamicControlActivities.cs")]
    public void MigratedSourceHasOneCopyInItsOwningModule(string expectedFile)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "WionAgent.sln")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        var executionPlane = Path.Combine(directory.FullName, "src", "ExecutionPlane");
        var fileName = Path.GetFileName(expectedFile);
        var copies = Directory.EnumerateFiles(executionPlane, fileName, SearchOption.AllDirectories);
        var source = Assert.Single(copies);
        Assert.Equal(Path.Combine(executionPlane, expectedFile.Replace('/', Path.DirectorySeparatorChar)), source);
    }
}
