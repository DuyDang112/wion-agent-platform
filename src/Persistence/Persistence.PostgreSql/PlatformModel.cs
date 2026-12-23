using Microsoft.EntityFrameworkCore;
using WionAgent.Persistence.PostgreSql.Configurations;

namespace WionAgent.Persistence.PostgreSql;

public static class PlatformModel
{
    public static void Configure(ModelBuilder model)
    {
        ControlMappings.Configure(model);
        ExecutionMappings.Configure(model);
        ParallelActivationMapping.Configure(model);
        GovernanceMappings.Configure(model);
        FinOpsMappings.Configure(model);
        IntegrationsMappings.Configure(model);
    }
}
