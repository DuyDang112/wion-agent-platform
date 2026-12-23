using Xunit;

namespace WionAgent.ControlPlane.Tests.Infrastructure;

public sealed class HostRollbackFactAttribute : FactAttribute
{
    internal const string PreviousBinaryVariable = "WION_TEST_CONTROL_PREVIOUS_BINARY";

    public HostRollbackFactAttribute()
    {
        if (!ControlHostFixture.Enabled ||
            string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PreviousBinaryVariable)))
        {
            Skip = "Requires the disposable Control host fixture and a saved previous Control Plane binary.";
        }
    }
}
