using System.Net;
using System.Net.Http.Json;
using WionAgent.Execution.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using Xunit;
using static WionAgent.Execution.Tests.Infrastructure.HttpGatewayActivity;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class HttpToolGatewayTests(ExecutionFixture fixture)
{
    private const string RotatedSecret = "synthetic-rotated-connector-token";

    [E2EFact]
    public async Task DeclarativeHttpTaskUsesPreparedInputInWorker()
    {
        await fixture.RestartWithProbeAsync("Task", enableTasks: true);
        try
        {
            var origin = new Uri(fixture.RegistryMcpEndpoint).GetLeftPart(UriPartial.Authority);
            var published = await HttpTaskFixture.PublishAsync(fixture.Admin, fixture.Tenant, origin);
            var start = await fixture.AdmitAsync(published.Deployment, 0, HttpTaskFixture.Input);

            var run = await fixture.TerminalAsync(start.RunId);

            ExecutionFixture.AssertAccounting(run, "completed", 0, 0);
            Assert.Equal("confirmed", await fixture.ToolStateAsync(start.RunId, "lookup"));
            Assert.Equal(HttpTaskFixture.Input, await fixture.Tenant.Runs.ReadAcceptedAsync(start.RunId, run.Result!.Output!, default));
        }
        finally
        {
            await fixture.RestoreTaskWorkerAsync();
        }
    }

    [E2EFact]
    public async Task CredentialRotationDuringTokenAcquisitionStopsSendAndFreshRunUsesNewCredential()
    {
        using var settings = new RouteSettings();
        using var tenant = await fixture.NewTenantAsync();
        var published = await HttpTaskFixture.PublishAsync(fixture.Admin, tenant, Origin, oauth: true);
        var start = await AdmitAsync(published);
        var engine = Guid.NewGuid().ToString();
        var (work, prepared) = await PrepareAsync(tenant, start, engine);
        var acquisitions = 0;
        var sends = 0;

        using var token = new ConnectorHandler(async request =>
        {
            var form = await request.Content!.ReadAsStringAsync();
            if (++acquisitions == 1)
            {
                Assert.Contains(ExecutionFixture.TaskConnectorToken, form);
                Assert.Equal("dispatching", (await ReceiptAsync(tenant, work.Scope))?.State);
                await published.RotateAsync(RotatedSecret, "test-client");
            }
            else
            {
                Assert.Contains(RotatedSecret, form);
            }

            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    token_type = "Bearer",
                    access_token = "access"
                })
            };
        });
        using var resource = new ConnectorHandler(request =>
        {
            Assert.Equal("access", request.Headers.Authorization?.Parameter);
            sends++;
            return Task.FromResult(JsonResponse());
        });

        var unknown = await InvokeAsync(tenant, work, prepared, resource, token);
        Assert.Equal(ActionState.Unknown, unknown.Value.State);
        Assert.Equal(0, sends);

        var (retry, reprepared) = await PrepareAsync(tenant, start, engine, attempt: 2);
        Assert.Equal(ActionState.Unknown, (await InvokeAsync(tenant, retry, reprepared, resource, token)).Value.State);
        await AssertUnknownAsync(tenant, retry, reprepared);
        Assert.Equal(1, acquisitions);
        Assert.Equal(0, sends);

        var (fresh, freshTask) = await PrepareAsync(tenant, await AdmitAsync(published), Guid.NewGuid().ToString());
        Assert.Equal(ActionState.Confirmed, (await InvokeAsync(tenant, fresh, freshTask, resource, token)).Value.State);
        Assert.Equal(2, acquisitions);
        Assert.Equal(1, sends);
    }

    [E2ETheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DurableInputReferenceIsCheckedAtClaimAndConfirmation(bool beforeClaim)
    {
        using var settings = new RouteSettings();
        using var tenant = await fixture.NewTenantAsync();
        var published = await HttpTaskFixture.PublishAsync(fixture.Admin, tenant, Origin);
        var (work, prepared) = await PrepareAsync(tenant, await AdmitAsync(published), Guid.NewGuid().ToString());
        var sends = 0;
        using var resource = new ConnectorHandler(async _ =>
        {
            sends++;
            await ReplaceInputReferenceAsync(fixture.Admin, tenant, work.Scope, prepared.Request.Input);
            return JsonResponse();
        });
        if (beforeClaim)
        {
            await ReplaceInputReferenceAsync(fixture.Admin, tenant, work.Scope, prepared.Request.Input);
        }

        var result = await InvokeAsync(tenant, work, prepared, resource);
        var receipt = await ReceiptAsync(tenant, work.Scope);
        if (beforeClaim)
        {
            Assert.Equal("tool_dispatch_denied", result.Error?.Code);
            Assert.Equal(0, sends);
            Assert.Null(receipt);
        }
        else
        {
            Assert.Equal(ActionState.Unknown, result.Value.State);
            Assert.Equal(1, sends);
            Assert.Equal("unknown", receipt?.State);
            Assert.Null(receipt?.Output);
        }

        Assert.Equal("running", Assert.Single(await tenant.Steps.ReadAsync(work.Scope.RunId, default)).State);
    }

    [E2EFact]
    public async Task RevocationAfterResponsePreventsConfirmation()
    {
        using var settings = new RouteSettings();
        using var tenant = await fixture.NewTenantAsync();
        var published = await HttpTaskFixture.PublishAsync(fixture.Admin, tenant, Origin);
        var (work, prepared) = await PrepareAsync(tenant, await AdmitAsync(published), Guid.NewGuid().ToString());
        var sends = 0;
        using var resource = new ConnectorHandler(async _ =>
        {
            sends++;
            await published.RevokeAsync();
            return JsonResponse();
        });

        Assert.Equal(ActionState.Unknown, (await InvokeAsync(tenant, work, prepared, resource)).Value.State);
        await AssertUnknownAsync(tenant, work, prepared);
        Assert.Equal(1, sends);
    }

    [E2EFact]
    public async Task ConfirmedReceiptReplaysAcrossRotationButRevokedGrantBlocksRelease()
    {
        using var settings = new RouteSettings();
        using var tenant = await fixture.NewTenantAsync();
        var published = await HttpTaskFixture.PublishAsync(fixture.Admin, tenant, Origin);
        var start = await AdmitAsync(published);
        var engine = Guid.NewGuid().ToString();
        var (work, prepared) = await PrepareAsync(tenant, start, engine);
        var sends = 0;
        using var resource = new ConnectorHandler(request =>
        {
            sends++;
            var scope = work.Scope;
            var key = $"wion:{scope.Project.OrganizationId:N}:{scope.Project.ProjectId:N}:{scope.RunId:N}:{scope.InvocationId:N}";
            Assert.Equal(key, Assert.Single(request.Headers.GetValues("Idempotency-Key")));
            return Task.FromResult(JsonResponse());
        });

        var first = (await InvokeAsync(tenant, work, prepared, resource)).Value;
        Assert.Equal(ActionState.Confirmed, first.State);
        await published.RotateAsync(RotatedSecret);
        await published.RevokeAsync();
        var (retry, reprepared) = await PrepareAsync(tenant, start, engine, attempt: 2);
        var repeated = (await InvokeAsync(tenant, retry, reprepared, resource)).Value;

        Assert.Equal(first, repeated);
        Assert.Equal(1, sends);
        var released = await retry.Journal.CompleteAsync(retry.Scope, new("completed", repeated.Output, null, null), default, reprepared);
        Assert.Equal(new StepResult("failed", null, null, "task_release_denied"), released.Value);
        Assert.Equal("confirmed", (await ReceiptAsync(tenant, retry.Scope))?.State);
        Assert.Null(await tenant.Runs.ReadAcceptedAsync(start.RunId, first.Output!, default));
    }
}
