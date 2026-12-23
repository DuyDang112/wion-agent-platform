using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.MAF;
using Xunit;
using WionAgent.Runtime.Models;

namespace WionAgent.Runtime.UnitTests.Operations;

public sealed class LocalCapacityLimiterTests
{
    [Fact]
    public async Task ProjectLimitDoesNotMonopolizeHostAndCancellationDoesNotLeakSlots()
    {
        using var limiter = new LocalCapacityLimiter(2, 1);
        var a = Scope();
        var b = Scope();
        var first = await limiter.AcquireAsync(a, "mock", default);
        Assert.True(first.IsSuccess);
        await using var heldA = first.Value;
        using var cancel = new CancellationTokenSource();
        var waiting = limiter.AcquireAsync(a, "mock", cancel.Token);
        Assert.False(waiting.IsCompleted);

        var second = await limiter.AcquireAsync(b, "mock", default);
        Assert.True(second.IsSuccess);
        await using var heldB = second.Value;
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await waiting);
        await heldA.DisposeAsync();
        await heldA.DisposeAsync(); // idempotent
        var replacement = await limiter.AcquireAsync(a, "mock", default);
        Assert.True(replacement.IsSuccess);
        await replacement.Value.DisposeAsync();
    }

    [Fact]
    public async Task GlobalWaitTimeoutReturnsUnavailableAndReleasesProjectSlot()
    {
        using var limiter = new LocalCapacityLimiter(1, 1);
        var a = Scope();
        var b = Scope();
        var first = await limiter.AcquireAsync(a, "mock", default);
        Assert.True(first.IsSuccess);
        await using var held = first.Value;
        var denied = await limiter.AcquireAsync(b, "mock", default);
        Assert.False(denied.IsSuccess);
        Assert.Equal("model_capacity_exhausted", denied.Error!.Code);
        await held.DisposeAsync();
        var next = await limiter.AcquireAsync(b, "mock", default);
        Assert.True(next.IsSuccess);
        await next.Value.DisposeAsync();
    }

    private static ExecutionScope Scope() =>
        new(new ProjectScope(Guid.NewGuid(), Guid.NewGuid()), Guid.NewGuid(), Guid.NewGuid(), "agent", 1, new(null, null));
}
