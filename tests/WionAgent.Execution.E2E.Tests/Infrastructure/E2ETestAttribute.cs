using Xunit;

namespace WionAgent.Execution.E2E.Tests.Infrastructure;

public sealed class E2EFactAttribute : FactAttribute
{
    public E2EFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("WION_TEST_E2E") != "true")
            Skip = "Opt in with WION_TEST_E2E=true and disposable PostgreSQL/Temporal.";
    }
}

public sealed class E2ETheoryAttribute : TheoryAttribute
{
    public E2ETheoryAttribute()
    {
        if (Environment.GetEnvironmentVariable("WION_TEST_E2E") != "true")
            Skip = "Opt in with WION_TEST_E2E=true and disposable PostgreSQL/Temporal.";
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ExecutionCollection : ICollectionFixture<ExecutionFixture>
{
    public const string Name = "Real execution plane";
}
