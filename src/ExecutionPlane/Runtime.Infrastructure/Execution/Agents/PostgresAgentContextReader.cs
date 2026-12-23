using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Reads only pinned sources, copies document evidence to encrypted run artifacts,
/// and recalls only successful, journaled predecessor-agent outputs within this run.</summary>
public sealed class PostgresAgentContextReader(NpgsqlDataSource db, PublishedCatalog catalog,
    RunActivityAuthorizer auth, ArtifactCrypto crypto) : IAgentContextReader
{
    public async Task<Result<AgentContextSnapshot>> ReadAsync(ExecutionScope scope, bool includeFunction,
        CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var run = await DynamicStepRows.LockRunAsync(c, tx, scope, ct);
        if (run is not { } current || current.State is not ("accepted" or "running") ||
            auth.BoundActivityType != DynamicExecution.AgentActivity ||
            !await auth.CheckDbAsync(c, tx, scope, ct))
            return Denied();
        var manifest = await catalog.ReadForRunAsync(c, tx, scope, current.Digest, ct);
        var plan = manifest.IsSuccess ? manifest.Value.Manifest.Plan : null;
        var node = DynamicExecution.Node(plan, scope.StepKey);
        if (node is not { Type: "agent" } || !ParallelReadiness.Allows(plan!, node, current.Cursor) ||
            await DynamicStepRows.GetPreparedInputAsync(c, tx, scope, ct) is not { } input)
            return Denied();
        var capability = await CapabilityReader.ReadAsync(c, tx, scope.Project, node, ct);
        if (capability?.AgentProfile is not { } profile)
            return !includeFunction && capability is not null
                ? Result<AgentContextSnapshot>.Success(AgentContextSnapshot.Empty) : Denied();

        if (!await AgentKnowledgeAccess.AllowsContextAsync(c, tx, scope, plan!, node, ct))
            return Denied();
        var items = new List<AgentEvidence>(8);
        foreach (var doc in profile.Knowledge.OrderBy(x => x.Id, StringComparer.Ordinal))
        {
            var json = DefinitionContent.Encode(doc);
            var reference = JsonPayload.Reference(ExecutionIdentity.Evidence(scope, doc.VersionId), json);
            var existing = await PostgresJsonArtifacts.GetAsync(crypto, c, tx, scope.Project, scope.RunId, reference.ArtifactId, ct);
            if (existing is null)
            {
                var saved = await PostgresJsonArtifacts.PutAsync(crypto, c, tx, scope.Project, scope.RunId,
                    reference, "agent_context", json, ct);
                if (!saved.IsSuccess)
                    return Result<AgentContextSnapshot>.Failure(saved.Error!);
            }
            else if (existing.Value.Reference != reference || existing.Value.Kind != "agent_context" ||
                existing.Value.Json != json)
                return Denied();
            items.Add(new($"{doc.Id}@{doc.Version}", "knowledge", reference, json));
        }
        if (node.MemoryFrom is { } sources)
        {
            if (!profile.AllowRunMemory)
                return Denied();
            foreach (var source in sources)
            {
                var row = await DynamicStepRows.ReadAsync(c, tx, scope, source, ct);
                if (row is not { State: "completed", Result.Output: { } output })
                    return Denied();
                var artifact = await PostgresJsonArtifacts.GetAsync(crypto, c, tx, scope.Project, scope.RunId, output.ArtifactId, ct);
                if (artifact is not { Kind: "candidate" } || artifact.Value.Reference != output)
                    return Denied();
                items.Add(new($"memory:{source}", "memory", output, artifact.Value.Json));
            }
        }
        if (node.ConversationMemory)
        {
            if (!profile.AllowConversationMemory)
                return Denied();
            var recalled = await ConversationMemory.ReadAsync(crypto, c, tx, scope, ct);
            if (!recalled.IsSuccess)
                return Result<AgentContextSnapshot>.Failure(recalled.Error!);
            if (recalled.Value is { } prior)
                items.Add(prior);
        }
        if (includeFunction)
        {
            var receipt = await ToolCallStore.ReadAsync(c, tx, scope, ct);
            if (receipt is not { State: "confirmed", Mutation: false, Output: { } output } ||
                receipt.Invocation != scope.InvocationId || receipt.Capability != node.FunctionVersionId ||
                receipt.InputDigest != input.Sha256)
                return Denied();
            var artifact = await PostgresJsonArtifacts.GetAsync(crypto, c, tx, scope.Project, scope.RunId, output.ArtifactId, ct);
            if (artifact is not { Kind: "tool_output" } || artifact.Value.Reference != output)
                return Denied();
            items.Add(new("function:lookup_order", "tool", output, artifact.Value.Json));
        }
        var snapshot = new AgentContextSnapshot(items);
        if (System.Text.Encoding.UTF8.GetByteCount(snapshot.Encode()) > 6_144)
            return Denied();
        await tx.CommitAsync(ct);
        return Result<AgentContextSnapshot>.Success(snapshot);
    }

    private static Result<AgentContextSnapshot> Denied() =>
        RuntimeErrors.Fail<AgentContextSnapshot>("agent_context_denied", ErrorKind.Forbidden);
}
