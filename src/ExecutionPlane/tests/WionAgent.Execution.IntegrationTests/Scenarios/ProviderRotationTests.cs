using System.Net;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Business.OrderManagement;
using WionAgent.Execution.Agent.Worker;
using WionAgent.Execution.Tests.Infrastructure;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Runtime.Models;
using WionAgent.Workflow.Definitions;
using Xunit;

namespace WionAgent.Execution.IntegrationTests.Scenarios;

[Collection(ExecutionCollection.Name)]
public sealed class ProviderRotationTests(ExecutionFixture fixture)
{
    private const string Original = "synthetic-original-model-key";
    private const string Rotated = "synthetic-rotated-model-key";
    private const string Input = """{"orderId":"ORD-1001","status":"delivered","refundable":true}""";

    [E2ETheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task CredentialChangeAfterClaimUsesCurrentKeyOrReleasesUnsentReservation(bool enabled)
    {
        using var tenant = await fixture.NewTenantAsync();
        using var vault = new ProviderCredentialVault(
            Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            "provider-rotation-test");
        await WriteCredentialAsync(tenant, vault, 1, Original);
        var (work, request, pins) = await PrepareAsync(tenant);
        var artifacts = work.Artifacts;
        var store = new PostgresModelCallStore(tenant.Db, tenant.Crypto, tenant.Catalog, work.Auth,
            tenant.EnvironmentFor("agent"));
        var sent = new List<string?>();
        using var http = new HttpClient(new HttpGatewayActivity.ConnectorHandler(message =>
        {
            sent.Add(message.Headers.Authorization?.Parameter);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        }));
        var router = CreateRouter(tenant, vault, http, artifacts);
        var provider = new RotateAfterClaim(router, async permit =>
        {
            await using var connection = await Db.OpenAsync(tenant.Db, tenant.Scope, default);
            var claim = await PostgresModelCallStore.ReadRowAsync(connection, null, request.Scope, request.CallId, default);
            Assert.NotNull(claim);
            Assert.Equal(ModelCallState.Dispatching, claim.Receipt.State);
            Assert.Equal(permit.Fence, claim.Fence);
            Assert.Equal(permit.Quote.MaximumUsd, claim.Reserved);
            await WriteCredentialAsync(tenant, vault, 2, enabled ? Rotated : null);
        });

        using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IPinnedAgentExecutionReader>(pins)
            .AddSingleton<IRunJsonArtifacts>(artifacts)
            .AddSingleton<IAgentContextReader>(new PostgresAgentContextReader(tenant.Db, tenant.Catalog, work.Auth, tenant.Crypto))
            .AddSingleton<IPublishedExecutionReader>(tenant.Catalog)
            .AddKeyedSingleton<IExecutionPolicy>("wionagent:model", new PinnedCapabilityExecutionPolicy(work.Auth, tenant.Catalog, true))
            .AddSingleton<IModelCallStore>(store)
            .AddScoped<IModelProvider>(_ => provider)
            .AddWionAgentModelRuntime()
            .BuildServiceProvider(validateScopes: true);
        using var activity = services.CreateScope();
        var gateway = activity.ServiceProvider.GetRequiredService<IModelGateway>();

        var result = await gateway.InferAsync(request, default);
        Assert.Equal(enabled ? "model_outcome_unknown" : "provider_not_enabled", result.Error?.Code);
        Assert.Equal(result.Error, (await gateway.InferAsync(request, default)).Error);

        var receipt = await store.ReadAsync(request.Scope, request.CallId, default);
        Assert.Equal(enabled ? ModelCallState.UnknownOutcome : ModelCallState.Failed, receipt.Value?.State);
        var run = await tenant.Runs.InspectAsync(request.Scope.RunId, default);
        Assert.NotNull(run);
        Assert.Equal(1, run.ModelCalls);
        Assert.Equal(0m, run.Spent);
        Assert.Equal(enabled ? BuiltInModelCatalog.OpenAiPrice.MaximumUsd : 0m, run.Reserved);
        if (enabled)
        {
            Assert.Equal(Rotated, Assert.Single(sent));
        }
        else
        {
            Assert.Empty(sent);
        }
    }

    private async Task<(BoundActivity Work, ModelRequest Request, PinnedAgentExecutionReader Pins)> PrepareAsync(
        TestTenant tenant)
    {
        await using var connection = await Db.OpenAsync(fixture.Admin, tenant.Scope, default);
        await using var enable = Db.Command(connection, null, tenant.Scope, Guid.Empty, """
            UPDATE execution.project_settings SET allow_openai=true WHERE org=@org AND project=@project
            """);
        Assert.Equal(1, await enable.ExecuteNonQueryAsync());

        var advisor = OrderManagementModule.Advisor;
        var definition = new WorkflowDefinition
        {
            Name = "provider-rotation",
            Entrypoint = "advice",
            InputSchema = advisor.InputSchema,
            Nodes =
            [
                new() { Id = "advice", Type = "agent", Uses = advisor.Reference, Next = "done" },
                new() { Id = "done", Type = "end", InputFrom = "advice", Outcome = "reviewed" }
            ]
        };
        var deployment = await new DefinitionPublisher(fixture.Admin)
            .PublishAsync(tenant.Scope, definition, [advisor], "openai", default);
        var admitted = await tenant.Runs.AdmitDynamicAsync(Guid.NewGuid(), deployment, 1m, Input, default);
        Assert.True(admitted.IsSuccess, admitted.Error?.Code);
        var work = new BoundActivity(tenant, admitted.Value, Guid.NewGuid().ToString(), "advice", "agent");
        await work.BindAsync();
        var step = await work.Preparation.PrepareAsync(work.Request, work.Scope, default);
        Assert.True(step.IsSuccess, step.Error?.Code);

        var pins = new PinnedAgentExecutionReader(tenant.Db, tenant.Catalog, work.Auth);
        var pinned = await pins.GetAsync(work.Scope, default);
        Assert.True(pinned.IsSuccess, pinned.Error?.Code);
        var prompt = ModelPrompt.Create(pinned.Value.Schemas, Input);
        var wire = ChatPayloadCodec.Encode(new(prompt.System, prompt.User));
        var input = await work.Artifacts.SaveAsync(work.Scope, ExecutionIdentity.ModelInput(work.Scope, 0), wire, default);
        Assert.True(input.IsSuccess, input.Error?.Code);
        var route = pinned.Value.Route;
        var request = new ModelRequest(
            work.Scope,
            ExecutionIdentity.Call(work.Scope, 0),
            route.ModelVersionId,
            work.Scope.RunId,
            input.Value,
            route.MaxOutputTokens);
        return (work, request, pins);
    }

    private static ProviderRouter CreateRouter(
        TestTenant tenant,
        ProviderCredentialVault vault,
        HttpClient http,
        IRunJsonArtifacts artifacts)
    {
        var options = new OpenAiProviderOptions(true);
        return new ProviderRouter(
            new(artifacts),
            new(http, options, artifacts, NullLogger<OpenAiChatProvider>.Instance),
            options,
            new(http, artifacts, NullLogger<AdditionalChatProvider>.Instance),
            new(tenant.Db, vault),
            tenant.Db);
    }

    private async Task WriteCredentialAsync(
        TestTenant tenant,
        ProviderCredentialVault vault,
        long revision,
        string? secret)
    {
        byte[]? encrypted = secret is null ? null : vault.EncryptBound(
            OrganizationProviderCredentials.Aad(tenant.Scope.OrganizationId, "openai", revision, vault.KeyId),
            secret);
        await using var connection = await Db.OpenAsync(fixture.Admin, tenant.Scope, default);
        await using var command = Db.Command(connection, null, tenant.Scope, Guid.Empty, """
            INSERT INTO execution.organization_model_providers(org,provider,revision,enabled,key_id,encrypted)
            VALUES(@org,'openai',@revision,@enabled,@key_id,@encrypted)
            ON CONFLICT(org,provider) DO UPDATE SET revision=excluded.revision,enabled=excluded.enabled,
                key_id=excluded.key_id,encrypted=excluded.encrypted
            """,
            ("revision", revision),
            ("enabled", secret is not null),
            ("key_id", vault.KeyId),
            ("encrypted", (object?)encrypted ?? DBNull.Value));
        Assert.Equal(1, await command.ExecuteNonQueryAsync());
    }

    private sealed class RotateAfterClaim(
        IModelProvider router,
        Func<ModelDispatchPermit, Task> rotate) : IModelProvider
    {
        private ModelDispatchPermit? _checkedPermit;

        public Task<Result<Unit>> PrepareAsync(
            ExecutionScope scope,
            PinnedModelRoute route,
            CancellationToken ct) =>
            router.PrepareAsync(scope, route, ct);

        public async Task<Result<Unit>> CheckBeforeSendAsync(
            ModelRequest request,
            PinnedModelRoute route,
            ModelDispatchPermit permit,
            CancellationToken ct)
        {
            Assert.Null(_checkedPermit);
            await rotate(permit);
            _checkedPermit = permit;
            return await router.CheckBeforeSendAsync(request, route, permit, ct);
        }

        public Task<Result<ModelResult>> SendAsync(
            ModelRequest request,
            ModelDispatchPermit permit,
            CancellationToken ct)
        {
            Assert.Same(_checkedPermit, permit);
            return router.SendAsync(request, permit, ct);
        }
    }
}
