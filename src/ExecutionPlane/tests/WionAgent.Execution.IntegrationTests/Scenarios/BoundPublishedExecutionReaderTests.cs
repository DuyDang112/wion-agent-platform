using Npgsql;
using WionAgent.Execution.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Infrastructure.Dynamic;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class BoundPublishedExecutionReaderTests(ExecutionFixture fixture)
{
    [E2EFact]
    public async Task CachedPlanStillRequiresExactAdmissionAndLiveBoundAttempt()
    {
        using var tenant = await fixture.NewTenantAsync();
        var deployment = await fixture.PublishAsync(tenant, fixture.Definitions.Read("refund-dynamic"));
        var admission = await tenant.Runs.AdmitDynamicAsync(
            Guid.NewGuid(),
            deployment,
            0.05m,
            ExecutionFixture.Eligible,
            default);
        Assert.True(admission.IsSuccess, admission.Error?.Code);
        var start = admission.Value;
        var engineId = Guid.NewGuid().ToString("N");
        var first = new BoundActivity(tenant, start, engineId, DynamicExecution.PlanStep, "plan");
        await first.BindAsync();

        var reader = new DynamicPlanReader(tenant.Db, new BoundPublishedExecutionReader(tenant.Catalog, first.Auth));
        var matching = await reader.LoadAsync(start, first.Scope, default);
        Assert.True(matching.IsSuccess, matching.Error?.Code);
        var differentRequest = start with
        {
            BusinessRef = "mismatched"
        };
        Assert.Equal(
            "plan_admission_mismatch",
            (await reader.LoadAsync(differentRequest, first.Scope, default)).Error?.Code);

        var retry = new BoundActivity(tenant, start, engineId, DynamicExecution.PlanStep, "plan", attempt: 2);
        await retry.BindAsync();
        Assert.Equal("plan_authority_denied", (await reader.LoadAsync(start, first.Scope, default)).Error?.Code);

        var retryReader = new DynamicPlanReader(tenant.Db, new BoundPublishedExecutionReader(tenant.Catalog, retry.Auth));
        Assert.True((await retryReader.LoadAsync(start, retry.Scope, default)).IsSuccess);
        await RevokeDeploymentAsync(tenant, deployment);
        Assert.Equal("plan_authority_denied", (await retryReader.LoadAsync(start, retry.Scope, default)).Error?.Code);
    }

    private async Task RevokeDeploymentAsync(TestTenant tenant, Guid deployment)
    {
        await using var connection = await fixture.Admin.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(
            """
            UPDATE execution.deployment_access SET enabled=false
            WHERE org=@org AND project=@project AND deployment_id=@deployment
            """,
            connection);
        command.Parameters.AddWithValue("org", tenant.Scope.OrganizationId);
        command.Parameters.AddWithValue("project", tenant.Scope.ProjectId);
        command.Parameters.AddWithValue("deployment", deployment);
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }
}
