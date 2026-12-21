using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Workflow.Definitions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Workflow.Compiler;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Immutable published manifest and content-addressed dependency reader. Live revocation is never cached.</summary>
public sealed class PublishedCatalog(NpgsqlDataSource db, PublishedSnapshotCache cache) : IPublishedExecutionReader
{
    public static string Digest(string json) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    public static string Encode<T>(T value) => JsonSerializer.Serialize(value);
    public async Task<Result<PublishedExecutionSnapshot>> ReadAsync(ProjectScope scope, Guid deploymentId, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, scope, ct);
        return await ReadAsync(c, null, scope, deploymentId, ct);
    }
    internal async Task<Result<PublishedExecutionSnapshot>> ReadAsync(NpgsqlConnection c, NpgsqlTransaction? tx, ProjectScope scope, Guid deploymentId, CancellationToken ct)
    {
        string json, digest;
        await using (var cmd = Db.Command(c, tx, scope, Guid.Empty, """
            SELECT canonical_json,digest FROM execution.deployments WHERE org=@org AND project=@project AND deployment_id=@id
            """, ("id", deploymentId)))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return Invalid();
            json = r.GetString(0); digest = r.GetString(1);
        }
        if (Digest(json) != digest) return Invalid();
        if (cache.TryGet(scope, deploymentId, digest, out var hit)) return Result<PublishedExecutionSnapshot>.Success(hit!);
        try
        {
            var m = JsonSerializer.Deserialize<PublishedExecutionManifest>(json);
            if (m is null || Encode(m) != json || m.DeploymentId != deploymentId || m.SideEffectsDisabled != !(m.Plan?.Nodes.Any(n => n.MutationApproval is not null) ?? false)
                || m.WorkflowType != (m.Plan is null ? "wionagent.provider-profile.v1" : DynamicExecution.WorkflowType) || m.WorkflowQueue != DefaultExecutionProfile.Queue(scope, DefaultExecutionProfile.WorkflowQueue)) return Invalid();
            var refs = new List<(Guid, string, string)>{(m.AgentVersionId,"agent",m.AgentDigest),(m.ModelVersionId,"model",m.ModelDigest),
                (m.ToolVersionId,"tool",m.ToolDigest),(m.PolicyVersionId,"policy",m.PolicyDigest),(m.PriceVersionId,"price",m.PriceDigest)};
            if (m.AgentModels is { } stepPins)
            {
                if (m.Plan is null || stepPins.Length > 32 || stepPins.Select(x => x.StepKey).Distinct(StringComparer.Ordinal).Count() != stepPins.Length ||
                    stepPins.Any(x => !m.Plan.Nodes.Any(n => n.Id == x.StepKey && n.Type == "agent"))) return Invalid();
                foreach (var step in stepPins)
                {
                    refs.Add((step.ModelVersionId, "model", step.ModelDigest));
                    refs.Add((step.PriceVersionId, "price", step.PriceDigest));
                }
            }
            var rows = new Dictionary<Guid, (string Kind, string Digest, string Json)>();
            await using (var cmd = Db.Command(c, tx, scope, Guid.Empty, """
                SELECT version_id,kind,digest,canonical_json FROM execution.published_versions
                WHERE org=@org AND project=@project AND version_id=ANY(@ids)
                """, ("ids", refs.Select(x => x.Item1).Distinct().ToArray())))
            await using (var r = await cmd.ExecuteReaderAsync(ct))
                while (await r.ReadAsync(ct)) rows.Add(r.GetGuid(0), (r.GetString(1), r.GetString(2), r.GetString(3)));
            if (rows.Count != refs.Select(x => x.Item1).Distinct().Count() || refs.Any(x => !rows.TryGetValue(x.Item1, out var row) || row.Kind != x.Item2 || row.Digest != x.Item3 || Digest(row.Json) != row.Digest)) return Invalid();
            T Parse<T>(Guid id) where T : class
            {
                var raw = rows[id].Json;
                var value = JsonSerializer.Deserialize<T>(raw);
                return value is not null && Encode(value) == raw ? value : throw new JsonException();
            }
            var a = Parse<PublishedAgentSpec>(m.AgentVersionId);
            var model = Parse<PublishedModelSpec>(m.ModelVersionId);
            var tool = Parse<PublishedToolSpec>(m.ToolVersionId);
            var policy = Parse<PublishedPolicySpec>(m.PolicyVersionId);
            var price = Parse<ModelCostQuote>(m.PriceVersionId);
            if (!Supported(m, a, model, tool, policy, price) ||
                (m.Plan is null) != DynamicExecution.IsProviderProfile(m.DeploymentId)) return Invalid();
            if (m.Plan is { } plan && (plan.CompilerVersion is not (WorkflowCompiler.Version or WorkflowCompiler.ExtendedVersion or WorkflowCompiler.TaskVersion) ||
                plan.Nodes is not { Length: >= 1 and <= 32 } ||
                (plan.CompilerVersion == WorkflowCompiler.TaskVersion) != plan.Nodes.Any(node => node.TaskKind is not null) ||
                plan.WorkflowVersionId != DefinitionContent.Id(DefinitionContent.Encode(plan with { WorkflowVersionId = Guid.Empty }))))
                return Invalid();
            if (m.Plan is { } compiled)
            {
                var raw = DefinitionContent.Encode(compiled);
                await using var version = Db.Command(c, tx, scope, Guid.Empty, """
                    SELECT EXISTS(SELECT 1 FROM execution.published_versions
                        WHERE org=@org AND project=@project AND version_id=@id AND kind='workflow'
                          AND digest=@digest AND canonical_json=@raw)
                    """, ("id", compiled.WorkflowVersionId), ("digest", DefinitionContent.Digest(raw)), ("raw", raw));
                if ((bool?)await version.ExecuteScalarAsync(ct) != true) return Invalid();
                if (compiled.CompilerVersion == WorkflowCompiler.TaskVersion)
                    foreach (var node in compiled.Nodes.Where(node => node.IsExecutable || node.TaskKind is not null))
                    {
                        var capability = await CapabilityReader.ReadAsync(c, tx, scope, node, ct);
                        if (capability is null || capability.TaskSpec?.Http is { } operation &&
                            !await DeclarativeTaskStore.VerifyOperationPinAsync(c, tx, scope, operation, ct)) return Invalid();
                    }
            }
            var stepModels = new Dictionary<string, AgentModelSnapshot>(StringComparer.Ordinal);
            foreach (var step in m.AgentModels ?? [])
            {
                var stepModel = Parse<PublishedModelSpec>(step.ModelVersionId);
                var stepPrice = Parse<ModelCostQuote>(step.PriceVersionId);
                if (stepModel.PriceVersionId != step.PriceVersionId || stepPrice.PriceVersionId != step.PriceVersionId ||
                    !ModelRegistry.Valid(step.ModelVersionId, stepModel, stepPrice)) return Invalid();
                stepModels.Add(step.StepKey, new(step, stepModel, stepPrice));
            }
            var snapshot = new PublishedExecutionSnapshot(m, digest, a, model, policy, tool, price)
            { StepModels = new System.Collections.ObjectModel.ReadOnlyDictionary<string, AgentModelSnapshot>(stepModels) };
            cache.Put(scope, snapshot);
            return Result<PublishedExecutionSnapshot>.Success(snapshot);
        }
        catch (JsonException) { return Invalid(); }
        catch (OverflowException) { return Invalid(); }
    }
    private static bool Supported(PublishedExecutionManifest m, PublishedAgentSpec a, PublishedModelSpec model, PublishedToolSpec tool, PublishedPolicySpec policy, ModelCostQuote price)
        => m.AgentVersionId == DefaultExecutionProfile.Agent && m.ToolVersionId == DefaultExecutionProfile.Tool && m.PolicyVersionId == DefaultExecutionProfile.Policy
        && a == new PublishedAgentSpec(DefaultExecutionProfile.Instruction, DefaultExecutionProfile.InputSchema, DefaultExecutionProfile.OutputSchema)
        && tool == new PublishedToolSpec("lookup-order", true, DefaultExecutionProfile.InitialJson, DefaultExecutionProfile.OrderJson)
        && policy == new PublishedPolicySpec(false, false, 0, 1, false, false)
        && price.PriceVersionId == m.PriceVersionId && model.PriceVersionId == m.PriceVersionId
        && ((m.DeploymentId == DefaultExecutionProfile.Deployment || m.Plan is not null && !DynamicExecution.IsProviderProfile(m.DeploymentId)) && m.ModelVersionId == DefaultExecutionProfile.Model
            && model == new PublishedModelSpec("mock", DefaultExecutionProfile.ModelName, DefaultExecutionProfile.OutputTokens, DefaultExecutionProfile.Price)
            && price == DefaultExecutionProfile.Quote
            || (m.DeploymentId == DefaultExecutionProfile.RealDeployment || m.Plan is not null && !DynamicExecution.IsProviderProfile(m.DeploymentId)) && m.ModelVersionId == DefaultExecutionProfile.RealModel
            && model == new PublishedModelSpec("openai", DefaultExecutionProfile.RealModelName, DefaultExecutionProfile.RealOutputTokens, DefaultExecutionProfile.RealPrice)
            && price == DemoPublisher.RealQuote
            || m.Plan is not null && !DynamicExecution.IsProviderProfile(m.DeploymentId) &&
                ModelRegistry.Valid(m.ModelVersionId, model, price));
    private static Result<PublishedExecutionSnapshot> Invalid() => RuntimeErrors.Fail<PublishedExecutionSnapshot>("published_pin_invalid", ErrorKind.Forbidden);
}

