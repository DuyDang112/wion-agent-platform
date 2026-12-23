using WionAgent.Persistence.Tests;
using Xunit;

namespace WionAgent.ControlPlane.Tests.Infrastructure;

public sealed class ControlPostgresFactAttribute : FactAttribute
{
    public ControlPostgresFactAttribute()
    {
        if (!PlatformTestPostgres.Enabled)
        {
            Skip = "Enable the disposable platform PostgreSQL fixture with WION_TEST_CONTROL_P1=true.";
        }
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ControlPostgresCollection : ICollectionFixture<PlatformTestPostgres>
{
    public const string Name = "Control Plane PostgreSQL";
}
