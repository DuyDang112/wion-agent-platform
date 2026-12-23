using System.Net.Http.Json;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Business.OrderManagement;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Workflow.Definitions;
using Xunit;
using static WionAgent.ControlPlane.Tests.GovernanceTestApi;

namespace WionAgent.ControlPlane.Tests.Governance.Fixtures;

internal sealed record ModelReservationProbe(
    PostgresModelCallStore Store,
    ModelRequest Request,
    ModelCostQuote Quote)
{
    private const string Node = "advice";

    private const string Input = """{"orderId":"ORD-1001","status":"delivered","refundable":true}""";

    internal Task<Result<ModelCallAdmission>> ClaimAsync(CancellationToken cancellationToken) =>
        Store.ClaimAsync(Request, new string('a', 64), Quote, cancellationToken);

    internal static async Task<ModelReservationProbe> PrepareAsync(
        GovernanceTestFixture fixture,
        HttpClient client,
        CancellationToken cancellationToken)
    {
        var deployment = await PublishAsync(client, cancellationToken);
        var catalog = new PublishedCatalog(fixture.Runtime, new PublishedSnapshotCache());
        var operatorEnvironment = fixture.Worker("operator");
        var operatorAuthority = new RunActivityAuthorizer(fixture.Runtime, operatorEnvironment, catalog);
        var runs = new PostgresRunStore(
            fixture.Runtime, fixture.Crypto, catalog, operatorAuthority, operatorEnvironment);
        var admitted = await runs.AdmitDynamicAsync(Guid.NewGuid(), deployment, 1m, Input, cancellationToken);
        Assert.True(admitted.IsSuccess, admitted.Error?.Code);

        var start = admitted.Value;
        var (scope, authority) = await BindAsync(fixture, catalog, start, cancellationToken);
        var preparer = new DynamicStepPreparation(fixture.Runtime, fixture.Crypto, catalog, authority);
        var step = await preparer.PrepareAsync(new(start, Node), scope, cancellationToken);
        Assert.True(step.IsSuccess, step.Error?.Code);

        var artifacts = new PostgresJsonArtifacts(fixture.Runtime, fixture.Crypto, authority);
        var artifact = await artifacts.SaveAsync(
            scope, ExecutionIdentity.ModelInput(scope, 0), """{"synthetic":true}""", cancellationToken);
        Assert.True(artifact.IsSuccess, artifact.Error?.Code);

        var read = await catalog.ReadAsync(scope.Project, deployment, cancellationToken);
        Assert.True(read.IsSuccess, read.Error?.Code);
        var pin = read.Value.ForStep(Node);
        var request = new ModelRequest(
            scope,
            ExecutionIdentity.Call(scope, 0),
            pin.Manifest.ModelVersionId,
            scope.RunId,
            artifact.Value,
            pin.Model.MaxOutputTokens);
        var store = new PostgresModelCallStore(
            fixture.Runtime, fixture.Crypto, catalog, authority, fixture.Worker("agent"));
        return new ModelReservationProbe(store, request, pin.Price);
    }

    private static async Task<(ExecutionScope Scope, RunActivityAuthorizer Authority)> BindAsync(
        GovernanceTestFixture fixture,
        PublishedCatalog catalog,
        WorkflowStart start,
        CancellationToken cancellationToken)
    {
        var scope = DynamicExecution.Scope(start, Node) with
        {
            AttemptNo = 1
        };
        var route = DynamicExecution.Route("agent");
        var authority = new RunActivityAuthorizer(fixture.Runtime, fixture.Worker("agent"), catalog);
        var binding = new ActivityBinding(
            scope,
            "default",
            ExecutionTopology.WorkflowId(start.Scope, start.RunId),
            Guid.NewGuid().ToString("N"),
            DynamicExecution.ActivityId(Node),
            route.Activity,
            ExecutionTopology.Queue(start.Scope, route.Queue),
            false);
        var bound = await authority.BindAsync(binding, cancellationToken);
        Assert.True(bound.IsSuccess, bound.Error?.Code);
        return (scope, authority);
    }

    private static async Task<Guid> PublishAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        var advisor = OrderManagementModule.Advisor;
        var workflow = new WorkflowDefinition
        {
            Name = "p5-budget-reservation",
            Entrypoint = Node,
            InputSchema = advisor.InputSchema,
            Nodes =
            [
                new() { Id = Node, Type = "agent", Uses = advisor.Reference, Next = "done" },
                new() { Id = "done", Type = "end", InputFrom = Node, Outcome = "reviewed" }
            ]
        };
        var published = await Body(client.PostAsJsonAsync(
            GovernanceTestFixture.Project + "/workflows/publish",
            new
            {
                workflow,
                provider = "mock"
            },
            cancellationToken));
        return published.GetProperty("deploymentId").GetGuid();
    }
}
