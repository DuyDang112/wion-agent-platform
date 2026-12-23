using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Tasks;
using WionAgent.Workflow.Definitions;
using Xunit;

namespace WionAgent.Runtime.UnitTests.Tasks;

public sealed class TaskRuntimeTests
{
    private const string Schema = """{"type":"object","required":["count"],"properties":{"count":{"type":"integer"}},"additionalProperties":false}""";
    private const string Input = """{"count":2}""";

    [Fact]
    public void RegistryRequiresExactlyOneExecutorForEachEnabledKind()
    {
        Assert.Throws<InvalidOperationException>(() => new TaskExecutorRegistry([], [TaskKind.Custom]));
        Assert.Throws<InvalidOperationException>(() => new TaskExecutorRegistry(
            [(TaskKind.Custom, typeof(Executor)), (TaskKind.Custom, typeof(Executor))],
            [TaskKind.Custom]));
    }

    [Theory]
    [InlineData((TaskKind)0, typeof(Executor))]
    [InlineData(TaskKind.Custom, typeof(string))]
    [InlineData(TaskKind.Custom, typeof(ITaskExecutor))]
    [InlineData(TaskKind.Custom, typeof(Executor<>))]
    public void RegistryRejectsInvalidMetadata(
        TaskKind kind,
        Type executorType)
    {
        Assert.Throws<InvalidOperationException>(() => new TaskExecutorRegistry([(kind, executorType)], []));
    }

    [Theory]
    [InlineData(TaskKind.Custom)]
    [InlineData(TaskKind.Http)]
    [InlineData(TaskKind.Mcp)]
    [InlineData(TaskKind.RegisteredTool)]
    public async Task DispatchesSamePreparedTaskToExecutor(TaskKind kind)
    {
        var task = Prepare(kind);
        var output = JsonPayload.Reference(ExecutionIdentity.StepOutput(task.Request.Scope), Input);
        var executor = new Executor(output);
        var registrations = new[] { (kind, typeof(Executor)) };
        var registry = new TaskExecutorRegistry(registrations, [kind]);
        registrations[0] = (kind, typeof(DeterministicTaskExecutor));
        var runtime = new TaskRuntime(registry, type =>
        {
            Assert.Equal(typeof(Executor), type);
            return executor;
        });

        var result = await runtime.ExecuteAsync(task, default);

        Assert.True(result.IsSuccess);
        Assert.Same(task, executor.Received);
        Assert.Equal(output, result.Value.Output);
    }

    [Fact]
    public async Task ResolvesOnlyThePinnedExecutorWithinEachActivityScope()
    {
        var task = Prepare(TaskKind.Custom);
        var output = JsonPayload.Reference(ExecutionIdentity.StepOutput(task.Request.Scope), Input);
        using var services = new ServiceCollection()
            .AddSingleton(new TaskExecutorRegistry(
                [(TaskKind.Custom, typeof(Executor)), (TaskKind.Rule, typeof(DeterministicTaskExecutor))],
                [TaskKind.Custom, TaskKind.Rule]))
            .AddScoped(_ => new Executor(output))
            .AddScoped<DeterministicTaskExecutor>(_ => throw new InvalidOperationException("Wrong executor resolved."))
            .AddScoped(sp => new TaskRuntime(
                sp.GetRequiredService<TaskExecutorRegistry>(),
                type => (ITaskExecutor)sp.GetRequiredService(type)))
            .BuildServiceProvider(validateScopes: true);

        Assert.Throws<InvalidOperationException>(() => services.GetRequiredService<TaskRuntime>());
        using var first = services.CreateScope();
        using var second = services.CreateScope();

        var firstResult = await first.ServiceProvider.GetRequiredService<TaskRuntime>()
            .ExecuteAsync(task, default);
        var firstExecutor = first.ServiceProvider.GetRequiredService<Executor>();
        var secondExecutor = second.ServiceProvider.GetRequiredService<Executor>();

        Assert.True(firstResult.IsSuccess);
        Assert.Same(task, firstExecutor.Received);
        Assert.NotSame(firstExecutor, secondExecutor);
        Assert.Null(secondExecutor.Received);

        var secondResult = await second.ServiceProvider.GetRequiredService<TaskRuntime>()
            .ExecuteAsync(task, default);

        Assert.True(secondResult.IsSuccess);
        Assert.Same(task, secondExecutor.Received);
    }

    [Fact]
    public async Task RejectsOutputFromDifferentInvocation()
    {
        var task = Prepare(TaskKind.Custom);
        var executor = new Executor(JsonPayload.Reference(Guid.NewGuid(), Input));
        var runtime = new TaskRuntime(new([(TaskKind.Custom, typeof(Executor))], [TaskKind.Custom]), _ => executor);

        var result = await runtime.ExecuteAsync(task, default);

        Assert.Equal("task_output_unbound", result.Error?.Code);
    }

    [Fact]
    public void PureOutputJsonStaysInProcess()
    {
        var reference = JsonPayload.Reference(Guid.NewGuid(), Input);
        var result = new TaskExecutionResult(reference)
        {
            PureOutputJson = Input
        };

        using var serialized = JsonDocument.Parse(JsonSerializer.Serialize(result));
        Assert.False(serialized.RootElement.TryGetProperty(nameof(result.PureOutputJson), out _));
        Assert.DoesNotContain(Input, result.ToString(), StringComparison.Ordinal);
    }

    private static PreparedTask Prepare(TaskKind kind)
    {
        var run = Guid.NewGuid();
        var scope = new ExecutionScope(new(Guid.NewGuid(), Guid.NewGuid()), run, Guid.NewGuid(), "sample", 1, new(null, null))
        {
            InvocationId = ExecutionIdentity.ForStep(run, "sample")
        };
        var definition = new CapabilityDefinition
        {
            Name = "sample",
            Kind = kind == TaskKind.Custom ? "activity" : "tool",
            HandlerKey = "sample.v1",
            InputSchema = Schema,
            OutputSchema = Schema
        };
        var pin = DefinitionContent.Pin(definition);
        return new(scope, new(pin.Id, pin.Digest, kind, definition, JsonPayload.Reference(Guid.NewGuid(), Input)), Input);
    }

    private sealed class Executor(ArtifactReference output) : ITaskExecutor
    {
        internal PreparedTask? Received
        {
            get; private set;
        }

        public Task<Result<TaskExecutionResult>> ExecuteAsync(
            PreparedTask task,
            CancellationToken ct)
        {
            Received = task;
            return Task.FromResult(Result<TaskExecutionResult>.Success(new(output)));
        }
    }

    private sealed class Executor<T> : ITaskExecutor
    {
        public Task<Result<TaskExecutionResult>> ExecuteAsync(
            PreparedTask task,
            CancellationToken ct) =>
            throw new InvalidOperationException("An open generic executor cannot be selected.");
    }
}
