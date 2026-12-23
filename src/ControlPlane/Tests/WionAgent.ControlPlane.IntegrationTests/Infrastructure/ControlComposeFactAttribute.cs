using Xunit;

namespace WionAgent.ControlPlane.Tests.Infrastructure;

public sealed class ControlComposeFactAttribute : FactAttribute
{
    public ControlComposeFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("WION_TEST_CONTROL") != "true")
        {
            Skip = "Run the Control Plane suite on disposable infrastructure.";
        }
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ControlComposeCollection
{
    public const string Name = "Standalone Control Plane";
}
