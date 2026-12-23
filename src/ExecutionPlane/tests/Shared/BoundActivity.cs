using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Infrastructure.Dynamic;
using Xunit;

namespace WionAgent.Execution.Tests.Infrastructure;

/// <summary>
/// Simulates trusted SDK metadata against a fresh test tenant with no pollers.
/// </summary>
internal sealed class BoundActivity(
    TestTenant tenant,
    WorkflowStart start,
    string engine,
    string node,
    string kind,
    int attempt = 1)
{
    internal ExecutionScope Scope { get; } = DynamicExecution.Scope(start, node) with { AttemptNo = attempt };
    private RunActivityAuthorizer? _auth;
    internal RunActivityAuthorizer Auth => _auth!;
    internal DynamicStepPreparation Preparation => new(tenant.Db, tenant.Crypto, tenant.Catalog, Auth);
    internal DynamicStepJournal Journal => new(tenant.Db, tenant.Crypto, tenant.Catalog, Auth);
    internal PostgresJsonArtifacts Artifacts => new(tenant.Db, tenant.Crypto, Auth);
    internal GraphControlExecutor Graph => new(tenant.Db, tenant.Crypto, tenant.Catalog, Auth);
    internal DynamicNodeRequest Request => new(start, node);

    internal async Task BindAsync()
    {
        var result = await TryBindAsync();
        Assert.True(result.IsSuccess, result.Error?.Code);
    }

    internal async Task<Result<BoundActivityContext>> TryBindAsync(string? workflowType = null)
    {
        var route = DynamicExecution.Route(kind);
        _auth = new(tenant.Db, tenant.EnvironmentFor(route.Pool), tenant.Catalog);
        var binding = new ActivityBinding(
            Scope,
            "default",
            ExecutionTopology.WorkflowId(start.Scope, start.RunId),
            engine,
            DynamicExecution.ActivityId(node),
            route.Activity,
            ExecutionTopology.Queue(start.Scope, route.Queue),
            kind == "end")
        {
            WorkflowType = workflowType ?? DynamicExecution.WorkflowType
        };
        return await Auth.BindAsync(binding, default);
    }
}
