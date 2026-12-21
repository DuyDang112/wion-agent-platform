using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Tasks;
using WionAgent.Workflow.Definitions;
using Xunit;

namespace WionAgent.Workflow.UnitTests.Tasks;

public sealed class TaskRuntimeTests
{
    private const string Schema = """{"type":"object","required":["count"],"properties":{"count":{"type":"integer"}},"additionalProperties":false}""";
    private const string ValidInput = """{"count":2}""";
    private static readonly CapabilityDefinition Definition = new()
    {
        Name = "sample",
        Kind = "activity",
        HandlerKey = "sample.v1",
        InputSchema = Schema,
        OutputSchema = Schema
    };

    [Fact]
    public void RegistryRequiresExactlyOneExecutorForEachEnabledKind()
    {
        Assert.Throws<InvalidOperationException>(() => new TaskExecutorRegistry([], [TaskKind.Custom]));
        Assert.Throws<InvalidOperationException>(() =>
            new TaskExecutorRegistry([(TaskKind.Custom, typeof(Executor)), (TaskKind.Custom, typeof(Executor))], [TaskKind.Custom]));
    }

    [Fact]
    public async Task ExecutesWithExactInputAndOutputIdentities()
    {
        var sample = new Sample(ValidInput);
        var result = await sample.Runtime.ExecuteAsync(sample.Request, default);
        Assert.True(result.IsSuccess);
        Assert.Equal(sample.Output, result.Value.Output);
        Assert.Equal(ValidInput, sample.Executed.Input);
        Assert.Equal(sample.Request, sample.Executed.Request);
    }

    [Fact]
    public async Task RejectsNonPreparedInputBeforeAnyArtifactRead()
    {
        var sample = new Sample(ValidInput);
        var result = await sample.Runtime.ExecuteAsync(sample.Request with
        {
            Input = JsonPayload.Reference(Guid.NewGuid(), ValidInput)
        }, default);
        Assert.Equal("task_pin_denied", result.Error?.Code);
        Assert.Equal(0, sample.Artifacts.Reads);
        Assert.Null(sample.Executed.Input);
    }

    [Fact]
    public async Task RejectsSchemaMismatchBeforeDispatch()
    {
        var sample = new Sample("""{"count":"2"}""");
        var result = await sample.Runtime.ExecuteAsync(sample.Request, default);
        Assert.Equal("node_input_invalid", result.Error?.Code);
        Assert.Null(sample.Executed.Input);
    }

    [Fact]
    public async Task RejectsOutputFromDifferentInvocation()
    {
        var sample = new Sample(ValidInput, Guid.NewGuid());
        var result = await sample.Runtime.ExecuteAsync(sample.Request, default);
        Assert.Equal("task_output_unbound", result.Error?.Code);
    }

    private sealed class Sample
    {
        public Sample(string input, Guid? outputId = null)
        {
            var run = Guid.NewGuid();
            var scope = new ExecutionScope(new(Guid.NewGuid(), Guid.NewGuid()), run, Guid.NewGuid(), "sample", 1, new(null, null))
            {
                InvocationId = ExecutionIdentity.ForStep(run, "sample")
            };
            var prepared = JsonPayload.Reference(Guid.NewGuid(), input);
            var pin = DefinitionContent.Pin(Definition);
            Request = new(scope, pin.Id, prepared);
            var definition = new PinnedTaskDefinition(pin.Id, pin.Digest, TaskKind.Custom, Definition, prepared);
            Output = JsonPayload.Reference(outputId ?? ExecutionIdentity.StepOutput(scope), ValidInput);
            Artifacts = new Artifacts(input);
            Executed = new Executor(Output);
            Runtime = new(new Reader(definition), Artifacts,
                new TaskExecutorRegistry([(TaskKind.Custom, typeof(Executor))], [TaskKind.Custom]), _ => Executed);
        }

        public TaskRuntime Runtime { get; }
        public TaskExecutionRequest Request { get; }
        public ArtifactReference Output { get; }
        public Executor Executed { get; }
        public Artifacts Artifacts { get; }
    }

    private sealed class Reader(PinnedTaskDefinition definition) : IPinnedTaskReader
    {
        public Task<Result<PinnedTaskDefinition>> GetAsync(ExecutionScope scope, Guid taskVersionId, CancellationToken ct) =>
            Task.FromResult(Result<PinnedTaskDefinition>.Success(definition));
    }

    private sealed class Artifacts(string json) : IRunJsonArtifacts
    {
        public int Reads { get; private set; }

        public Task<Result<string>> ReadAsync(ExecutionScope scope, ArtifactReference reference, CancellationToken ct)
        {
            Reads++;
            return Task.FromResult(Result<string>.Success(json));
        }

        public Task<Result<ArtifactReference>> SaveAsync(ExecutionScope scope, Guid artifactId, string json, CancellationToken ct) =>
            throw new NotSupportedException();
    }

    private sealed class Executor(ArtifactReference output) : ITaskExecutor
    {
        public string? Input { get; private set; }
        public TaskExecutionRequest? Request { get; private set; }

        public Task<Result<TaskExecutionResult>> ExecuteAsync(PinnedTaskDefinition task,
            TaskExecutionRequest request, string input, CancellationToken ct)
        {
            Input = input;
            Request = request;
            return Task.FromResult(Result<TaskExecutionResult>.Success(new(output)));
        }
    }
}
