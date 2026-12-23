using Xunit;

namespace WionAgent.Persistence.IntegrationTests;

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("WION_TEST_PERSISTENCE") != "true")
        {
            Skip = "Opt in with WION_TEST_PERSISTENCE=true and disposable PostgreSQL.";
        }
    }
}
