using WionAgent.Runtime.Abstractions.Operations;
using Xunit;

namespace WionAgent.Runtime.UnitTests.Operations;

public sealed class TelemetryTests
{
    [Fact]
    public void UnknownMetricLabelCannotExpandCardinalityAndFailedDiscoveryRemovesReadiness()
    {
        ExecutionTelemetry.CycleSucceeded(3);
        Assert.True(ExecutionTelemetry.Ready);
        ExecutionTelemetry.Record("untrusted-content-never-export");
        ExecutionTelemetry.Record("model_ok");
        string metrics = ExecutionTelemetry.Prometheus();
        Assert.DoesNotContain("untrusted-content-never-export", metrics);
        Assert.Contains("wionagent_worker_assignments 3", metrics);
        Assert.Contains("wionagent_worker_ready 1", metrics);
        ExecutionTelemetry.CycleFailed();
        Assert.False(ExecutionTelemetry.Ready);
    }
}
