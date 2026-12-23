using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Planning.Workflows;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Reads immutable manifests and verifies content-addressed dependencies in project scope.</summary>
public sealed class PublishedCatalog(NpgsqlDataSource db, PublishedSnapshotCache cache) : IPublishedExecutionReader
{
    public static string Digest(string json) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));

    public static string Encode<T>(T value) => JsonSerializer.Serialize(value);

    public async Task<Result<PublishedExecutionSnapshot>> ReadAsync(ProjectScope scope, Guid deploymentId, CancellationToken ct)
    {
        await using var connection = await Db.OpenAsync(db, scope, ct);
        return await ReadAsync(connection, null, scope, deploymentId, ct);
    }

    internal Task<Result<PublishedExecutionSnapshot>> ReadAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        ProjectScope scope,
        Guid deploymentId,
        CancellationToken ct) =>
        ReadManifestAsync(connection, transaction, scope, deploymentId, null, ct);

    internal Task<Result<PublishedExecutionSnapshot>> ReadForRunAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        ExecutionScope scope,
        string admittedDigest,
        CancellationToken ct)
    {
        // The digest comes from the exact scoped run row, never from workflow input.
        return cache.TryGet(scope.Project, scope.DeploymentId, admittedDigest, out var hit)
            ? Task.FromResult(Result<PublishedExecutionSnapshot>.Success(hit!))
            : ReadManifestAsync(connection, transaction, scope.Project, scope.DeploymentId, admittedDigest, ct);
    }

    private async Task<Result<PublishedExecutionSnapshot>> ReadManifestAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        ProjectScope scope,
        Guid deploymentId,
        string? admittedDigest,
        CancellationToken ct)
    {
        string json;
        string digest;
        await using (var command = Db.Command(connection, transaction, scope, Guid.Empty, """
            SELECT canonical_json,digest FROM execution.deployments WHERE org=@org AND project=@project AND deployment_id=@id
            """, ("id", deploymentId)))
        await using (var row = await command.ExecuteReaderAsync(ct))
        {
            if (!await row.ReadAsync(ct))
            {
                return Invalid();
            }

            json = row.GetString(0);
            digest = row.GetString(1);
        }

        if ((admittedDigest is not null && admittedDigest != digest) || Digest(json) != digest)
        {
            return Invalid();
        }

        if (cache.TryGet(scope, deploymentId, digest, out var hit))
        {
            return Result<PublishedExecutionSnapshot>.Success(hit!);
        }

        try
        {
            var snapshot = await ReadSnapshotAsync(connection, transaction, scope, deploymentId, json, digest, ct);
            if (snapshot is null)
            {
                return Invalid();
            }

            cache.Put(scope, snapshot);
            return Result<PublishedExecutionSnapshot>.Success(snapshot);
        }
        catch (Exception error) when (error is JsonException or OverflowException)
        {
            return Invalid();
        }
    }

    private static async Task<PublishedExecutionSnapshot?> ReadSnapshotAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        ProjectScope scope,
        Guid deploymentId,
        string json,
        string digest,
        CancellationToken ct)
    {
        var manifest = JsonSerializer.Deserialize<PublishedExecutionManifest>(json);
        if (manifest is null || Encode(manifest) != json || !MatchesRoute(manifest, scope, deploymentId) ||
            CollectReferences(manifest) is not { } references)
        {
            return null;
        }

        var versions = new PublishedVersionReader(connection, transaction, scope);
        var rows = await versions.ReadAsync(references, ct);
        if (rows is null)
        {
            return null;
        }

        var agent = rows[manifest.AgentVersionId].Parse<PublishedAgentSpec>();
        var model = rows[manifest.ModelVersionId].Parse<PublishedModelSpec>();
        var tool = rows[manifest.ToolVersionId].Parse<PublishedToolSpec>();
        var policy = rows[manifest.PolicyVersionId].Parse<PublishedPolicySpec>();
        var price = rows[manifest.PriceVersionId].Parse<ModelCostQuote>();
        if (!Supported(manifest, agent, model, tool, policy, price) ||
            manifest.Plan is { } plan && !await versions.VerifyWorkflowPinsAsync(plan, rows, ct) ||
            ReadStepModels(manifest.AgentModels, rows) is not { } stepModels)
        {
            return null;
        }

        return new PublishedExecutionSnapshot(manifest, digest, agent, model, policy, tool, price)
        {
            StepModels = stepModels
        };
    }

    private static bool MatchesRoute(PublishedExecutionManifest manifest, ProjectScope scope, Guid deployment)
    {
        var plan = manifest.Plan;
        var profile = plan is null;
        return manifest.DeploymentId == deployment && profile == BootstrapProviderProfiles.IsProfile(deployment) &&
            (plan is null || WorkflowPlanValidator.IsValid(plan)) &&
            manifest.SideEffectsDisabled == !(plan?.Nodes.Any(node => node.MutationApproval is not null) ?? false) &&
            manifest.WorkflowType == (plan is null
                ? BootstrapProviderProfiles.WorkflowType
                : DynamicExecution.WorkflowType) &&
            manifest.WorkflowQueue == ExecutionTopology.Queue(
                scope, profile ? BootstrapProviderProfiles.MetadataQueue : ExecutionTopology.WorkflowQueue);
    }

    private static List<PublishedVersionReader.Pin>? CollectReferences(PublishedExecutionManifest manifest)
    {
        List<PublishedVersionReader.Pin> references =
        [
            new(manifest.AgentVersionId, "agent", manifest.AgentDigest),
            new(manifest.ModelVersionId, "model", manifest.ModelDigest),
            new(manifest.ToolVersionId, "tool", manifest.ToolDigest),
            new(manifest.PolicyVersionId, "policy", manifest.PolicyDigest),
            new(manifest.PriceVersionId, "price", manifest.PriceDigest)
        ];

        if (manifest.Plan is { } workflow)
        {
            PublishedVersionReader.AddWorkflowPins(workflow, references);
        }

        if (manifest.AgentModels is { } pins)
        {
            var plan = manifest.Plan;
            if (plan is null || pins.Length > 32 || pins.Any(pin => pin is null) ||
                pins.Select(pin => pin.StepKey).Distinct(StringComparer.Ordinal).Count() != pins.Length ||
                pins.Any(pin => !plan.Nodes.Any(node => node.Id == pin.StepKey && node.Type == "agent")))
            {
                return null;
            }

            foreach (var pin in pins)
            {
                references.Add(new(pin.ModelVersionId, "model", pin.ModelDigest));
                references.Add(new(pin.PriceVersionId, "price", pin.PriceDigest));
            }
        }

        return references;
    }

    private static ReadOnlyDictionary<string, AgentModelSnapshot>? ReadStepModels(
        AgentModelPin[]? pins,
        Dictionary<Guid, PublishedVersionReader.Row> rows)
    {
        var stepModels = new Dictionary<string, AgentModelSnapshot>(StringComparer.Ordinal);
        foreach (var pin in pins ?? [])
        {
            var model = rows[pin.ModelVersionId].Parse<PublishedModelSpec>();
            var price = rows[pin.PriceVersionId].Parse<ModelCostQuote>();
            if (model.PriceVersionId != pin.PriceVersionId || price.PriceVersionId != pin.PriceVersionId ||
                !ModelRegistry.Valid(pin.ModelVersionId, model, price))
            {
                return null;
            }

            stepModels.Add(pin.StepKey, new(pin, model, price));
        }

        return new(stepModels);
    }

    private static bool Supported(
        PublishedExecutionManifest manifest,
        PublishedAgentSpec agent,
        PublishedModelSpec model,
        PublishedToolSpec tool,
        PublishedPolicySpec policy,
        ModelCostQuote price) =>
        manifest.AgentVersionId == BootstrapProviderProfiles.AgentVersionId &&
        manifest.ToolVersionId == BootstrapProviderProfiles.ToolVersionId &&
        manifest.PolicyVersionId == BootstrapProviderProfiles.PolicyVersionId &&
        agent == BootstrapProviderProfiles.Agent && tool == BootstrapProviderProfiles.Tool &&
        policy == BootstrapProviderProfiles.Policy &&
        price.PriceVersionId == manifest.PriceVersionId && model.PriceVersionId == manifest.PriceVersionId &&
        (manifest.Plan is not null || manifest.ModelVersionId == (manifest.DeploymentId == BootstrapProviderProfiles.MockDeploymentId
            ? BuiltInModelCatalog.MockVersionId : BuiltInModelCatalog.OpenAiVersionId)) &&
        ModelRegistry.Valid(manifest.ModelVersionId, model, price);

    private static Result<PublishedExecutionSnapshot> Invalid() =>
        RuntimeErrors.Fail<PublishedExecutionSnapshot>("published_pin_invalid", ErrorKind.Forbidden);
}
