using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure;

public sealed record ToolClaim(bool MayDispatch, ArtifactReference? Output);
internal sealed record ToolCallRow(Guid Invocation, Guid Capability, string InputDigest, string Handler,
    bool Mutation, int Attempt, string State, ArtifactReference? Output, string? RequestFingerprint);

/// <summary>Persist a send-once permit before I/O; confirm output and receipt in one transaction.</summary>
public sealed partial class ToolCallStore(NpgsqlDataSource db, ArtifactCrypto crypto, PublishedCatalog catalog,
    RunActivityAuthorizer auth)
{
    public async Task<Result<ToolClaim>> ClaimAsync(ToolRequest request, string handler, bool mutation, bool allowNewDispatch,
        CancellationToken ct, string? requestFingerprint = null, long httpRevision = 0)
    {
        var scope = request.Scope;
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var settings = await ProjectExecutionPolicy.ReadAsync(c, tx, scope.Project, false, ct);
        var run = await DynamicStepRows.LockRunAsync(c, tx, scope, ct);
        if (run is not { } current || current.State is not ("accepted" or "running") ||
            !await auth.CheckDbAsync(c, tx, scope, ct))
            return Denied<ToolClaim>();
        var pin = await catalog.ReadAsync(c, tx, scope.Project, scope.DeploymentId, ct);
        var plan = pin.IsSuccess && pin.Value.Digest == current.Digest ? pin.Value.Manifest.Plan : null;
        var node = DynamicExecution.Node(plan, scope.StepKey);
        var inline = auth.BoundActivityType == DynamicExecution.AgentActivity;
        if (plan is null || node is null ||
            (inline ? node.Type != "agent" || mutation || node.FunctionVersionId != request.ToolVersionId
                : auth.BoundActivityType != DynamicExecution.ToolActivity || node.Type != "tool" || node.CapabilityVersionId != request.ToolVersionId) ||
            !ParallelReadiness.Allows(plan, node, current.Cursor) ||
            await DynamicStepRows.GetPreparedInputAsync(c, tx, scope, ct) != request.Input) return Denied<ToolClaim>();
        var cap = inline ? await CapabilityReader.ReadFunctionAsync(c, tx, scope.Project, node, ct)
            : await CapabilityReader.ReadAsync(c, tx, scope.Project, node, ct);
        if (inline && (!await AgentFunctionReceipt.HasIntentAsync(crypto, c, tx, scope, ct) ||
            !await AgentKnowledgeAccess.AllowsContextAsync(c, tx, scope, plan, node, ct) ||
            node.ConversationMemory && !(await ConversationMemory.ReadAsync(crypto, c, tx, scope, ct)).IsSuccess)) return Denied<ToolClaim>();
        if (cap is null || cap.HandlerKey != handler || cap.ReadOnly == mutation ||
            request.SideEffectsDisabled == mutation ||
            (mutation && (pin.Value.Manifest.SideEffectsDisabled ||
                request.BusinessActionKey != ActionKey(scope) ||
                !await MutationPolicy.AllowsAsync(c, tx, scope, node, request.Input, ct))) ||
            (!mutation && request.BusinessActionKey is not null)) return Denied<ToolClaim>();

        if (inline)
        {
            var stored = await PostgresJsonArtifacts.GetAsync(crypto, c, tx, scope.Project, scope.RunId, request.Input.ArtifactId, ct);
            if (stored is null || stored.Value.Reference != request.Input ||
                !BoundedObjectSchema.Validate(stored.Value.Json, cap.InputSchema)) return Denied<ToolClaim>();
        }

        var prior = await ReadAsync(c, tx, scope, ct);
        if (prior is not null)
        {
            if (prior.Invocation != scope.InvocationId || prior.Capability != request.ToolVersionId ||
                prior.InputDigest != request.Input.Sha256 || prior.Handler != handler || prior.Mutation != mutation ||
                prior.RequestFingerprint != requestFingerprint)
                return Denied<ToolClaim>();
            if (prior.State != "confirmed")
            {
                await SetUnknownAsync(c, tx, scope, ct);
                await tx.CommitAsync(ct);
            }
            return Result<ToolClaim>.Success(new(false, prior.Output));
        }
        if (settings is null || (mutation && !settings.Mutations))
            return RuntimeErrors.Fail<ToolClaim>("project_mutation_disabled", ErrorKind.Forbidden);
        if (McpRegistry.IsHandler(handler) && !await McpRegistry.AllowsAsync(c, tx, scope.Project, request.ToolVersionId, handler, ct))
            return Denied<ToolClaim>();
        if (cap.TaskSpec?.Http is not null && (httpRevision < 1 || requestFingerprint is not { Length: 64 } ||
            !await DeclarativeTaskStore.AllowsAsync(c, tx, scope.Project, request.ToolVersionId, cap, ct, httpRevision)))
            return Denied<ToolClaim>();
        if (!allowNewDispatch) return RuntimeErrors.Fail<ToolClaim>("connector_disabled", ErrorKind.Forbidden);
        await using (var insert = Db.Command(c, tx, scope, """
            INSERT INTO execution.tool_calls(org,project,run_id,node_id,invocation_id,capability_version,input_digest,
                handler_key,mutation,dispatch_attempt,state,request_fingerprint)
            VALUES(@org,@project,@run,@node,@invocation,@cap,@digest,@handler,@mutation,@attempt,'dispatching',NULLIF(@fingerprint,''))
            """, ("node", scope.StepKey), ("invocation", scope.InvocationId), ("cap", request.ToolVersionId),
            ("digest", request.Input.Sha256), ("handler", handler), ("mutation", mutation), ("attempt", scope.AttemptNo),
            ("fingerprint", requestFingerprint ?? "")))
            await insert.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
        return Result<ToolClaim>.Success(new(true, null));
    }

    public async Task<Result<ArtifactReference>> ConfirmAsync(ToolRequest request, string json, CancellationToken ct,
        long mcpRevision = 0, long httpRevision = 0)
    {
        var scope = request.Scope;
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        if ((mcpRevision != 0 || httpRevision != 0) && await ProjectExecutionPolicy.ReadAsync(c, tx, scope.Project, false, ct) is null)
            return Denied<ArtifactReference>();
        if (!await PostgresRunStore.IsActiveAsync(c, tx, scope, true, ct) || !await auth.CheckDbAsync(c, tx, scope, ct))
            return Denied<ArtifactReference>();
        var row = await ReadAsync(c, tx, scope, ct);
        var pin = await catalog.ReadAsync(c, tx, scope.Project, scope.DeploymentId, ct);
        var node = pin.IsSuccess ? DynamicExecution.Node(pin.Value.Manifest.Plan, scope.StepKey) : null;
        var cap = node is null ? null : auth.BoundActivityType == DynamicExecution.AgentActivity
            ? await CapabilityReader.ReadFunctionAsync(c, tx, scope.Project, node, ct)
            : await CapabilityReader.ReadAsync(c, tx, scope.Project, node, ct);
        if (row is not { State: "dispatching" } || row.Attempt != scope.AttemptNo || row.Invocation != scope.InvocationId ||
            row.Capability != request.ToolVersionId || row.InputDigest != request.Input.Sha256 ||
            cap is null || !JsonPayload.IsValid(json) || !BoundedObjectSchema.Validate(json, cap.OutputSchema))
            return Denied<ArtifactReference>();
        if (mcpRevision != 0 && !await McpRegistry.AllowsAsync(c, tx, scope.Project, request.ToolVersionId, row.Handler, ct, mcpRevision))
            return Denied<ArtifactReference>();
        if (cap.TaskSpec?.Http is not null && (httpRevision < 1 || row.RequestFingerprint is null ||
            !await DeclarativeTaskStore.AllowsAsync(c, tx, scope.Project, request.ToolVersionId, cap, ct, httpRevision)))
            return Denied<ArtifactReference>();
        var reference = JsonPayload.Reference(ExecutionIdentity.StepOutput(scope), json);
        var saved = await PostgresJsonArtifacts.PutAsync(crypto, c, tx, scope.Project, scope.RunId, reference, "tool_output", json, ct);
        if (!saved.IsSuccess) return saved;
        await using var update = Db.Command(c, tx, scope, """
            UPDATE execution.tool_calls SET state='confirmed',output_ref=@output,finished_at=clock_timestamp()
            WHERE org=@org AND project=@project AND run_id=@run AND node_id=@node AND state='dispatching' AND dispatch_attempt=@attempt
            """, ("node", scope.StepKey), ("attempt", scope.AttemptNo), ("output", PublishedCatalog.Encode(reference)));
        if (await update.ExecuteNonQueryAsync(ct) != 1) return Denied<ArtifactReference>();
        await tx.CommitAsync(ct);
        return saved;
    }

    public static string ActionKey(ExecutionScope scope) =>
        $"wion:{scope.Project.OrganizationId:N}:{scope.Project.ProjectId:N}:{scope.RunId:N}:{scope.InvocationId:N}";

    private static Result<T> Denied<T>() => RuntimeErrors.Fail<T>("tool_dispatch_denied", ErrorKind.Forbidden);
}
