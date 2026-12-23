using Xunit;

namespace WionAgent.ControlPlane.Tests.Infrastructure;

public sealed class ControlHostFactAttribute : FactAttribute
{
    public ControlHostFactAttribute()
    {
        if (!ControlHostFixture.Enabled)
        {
            Skip = "Set WION_TEST_CONTROL_P0=true to run the disposable Control host and PostgreSQL fixture.";
        }
    }
}
