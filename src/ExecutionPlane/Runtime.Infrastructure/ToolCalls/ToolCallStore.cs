using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;
using WionAgent.Runtime.Tools;

namespace WionAgent.Runtime.Infrastructure;

internal sealed record ToolCallRow(
    Guid Invocation,
    Guid Capability,
    string InputDigest,
    string Handler,
    bool Mutation,
    int Attempt,
    string State,
    ArtifactReference? Output,
    string? RequestFingerprint);

/// <summary>
/// Persists a send-once permit before I/O and confirms output and receipt in one transaction.
/// </summary>
internal sealed partial class ToolCallStore(
    NpgsqlDataSource db,
    ArtifactCrypto crypto,
    ToolCallAuthority authority,
    RunActivityAuthorizer auth) : IToolCallStore
{
    public async Task<Result<ToolClaim>> ClaimAsync(
        ToolInvocation invocation,
        ToolDispatch dispatch,
        bool allowNewDispatch,
        CancellationToken ct)
    {
        var scope = invocation.Scope;
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var settings = await ProjectExecutionPolicy.ReadAsync(c, tx, scope.Project, false, ct);
        if (await authority.VerifyAsync(c, tx, invocation, ct) is not { } capability ||
            !ToolCallAuthority.MatchesRoute(capability, dispatch))
        {
            return Denied<ToolClaim>();
        }

        var prior = await ReadAsync(c, tx, scope, ct);
        if (prior is not null)
        {
            return await ReplayAsync(c, tx, invocation, dispatch, prior, ct);
        }

        if (settings is null || invocation.Mutation && !settings.Mutations)
        {
            return RuntimeErrors.Fail<ToolClaim>("project_mutation_disabled", ErrorKind.Forbidden);
        }

        if (!await ToolCallAuthority.AllowsRouteAsync(c, tx, invocation, dispatch, ct))
        {
            return Denied<ToolClaim>();
        }

        if (!allowNewDispatch)
        {
            return RuntimeErrors.Fail<ToolClaim>("connector_disabled", ErrorKind.Forbidden);
        }

        await InsertClaimAsync(c, tx, invocation, dispatch.Fingerprint, ct);
        await tx.CommitAsync(ct);
        return Result<ToolClaim>.Success(new(true, null));
    }

    public async Task<Result<ArtifactReference>> ConfirmAsync(
        ToolInvocation invocation,
        ToolDispatch dispatch,
        string json,
        CancellationToken ct)
    {
        var scope = invocation.Scope;
        await using var c = await Db.OpenAsync(db, scope.Project, ct);
        await using var tx = await c.BeginTransactionAsync(ct);
        var settings = await ProjectExecutionPolicy.ReadAsync(c, tx, scope.Project, false, ct);
        if (settings is null || invocation.Mutation && !settings.Mutations ||
            await authority.VerifyAsync(c, tx, invocation, ct) is not { } capability ||
            !ToolCallAuthority.MatchesRoute(capability, dispatch))
        {
            return Denied<ArtifactReference>();
        }

        var row = await ReadAsync(c, tx, scope, ct);
        if (row is not { State: "dispatching" } || row.Attempt != scope.AttemptNo || !MatchesReceipt(row, invocation, dispatch) ||
            !await ToolCallAuthority.AllowsRouteAsync(c, tx, invocation, dispatch, ct) ||
            !JsonPayload.IsValid(json) || !BoundedObjectSchema.Validate(json, capability.OutputSchema))
        {
            return Denied<ArtifactReference>();
        }

        var reference = JsonPayload.Reference(ExecutionIdentity.StepOutput(scope), json);
        var saved = await PostgresJsonArtifacts.PutAsync(crypto, c, tx, scope.Project, scope.RunId, reference, "tool_output", json, ct);
        if (!saved.IsSuccess)
        {
            return saved;
        }

        await using var update = Db.Command(c, tx, scope, """
            UPDATE execution.tool_calls SET state='confirmed',output_ref=@output,finished_at=clock_timestamp()
            WHERE org=@org AND project=@project AND run_id=@run AND node_id=@node AND state='dispatching' AND dispatch_attempt=@attempt
            """,
            ("node", scope.StepKey),
            ("attempt", scope.AttemptNo),
            ("output", PublishedCatalog.Encode(reference)));
        if (await update.ExecuteNonQueryAsync(ct) != 1)
        {
            return Denied<ArtifactReference>();
        }

        await tx.CommitAsync(ct);
        return saved;
    }

    private static async Task InsertClaimAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ToolInvocation invocation,
        string? fingerprint,
        CancellationToken ct)
    {
        var scope = invocation.Scope;
        await using var insert = Db.Command(connection, transaction, scope, """
            INSERT INTO execution.tool_calls(org,project,run_id,node_id,invocation_id,capability_version,input_digest,
                handler_key,mutation,dispatch_attempt,state,request_fingerprint)
            VALUES(@org,@project,@run,@node,@invocation,@cap,@digest,@handler,@mutation,@attempt,'dispatching',NULLIF(@fingerprint,''))
            """,
            ("node", scope.StepKey),
            ("invocation", scope.InvocationId),
            ("cap", invocation.Version),
            ("digest", invocation.Input.Sha256),
            ("handler", invocation.Handler),
            ("mutation", invocation.Mutation),
            ("attempt", scope.AttemptNo),
            ("fingerprint", fingerprint ?? ""));
        await insert.ExecuteNonQueryAsync(ct);
    }

    private static bool MatchesReceipt(ToolCallRow row, ToolInvocation invocation, ToolDispatch dispatch) =>
        row.Invocation == invocation.Scope.InvocationId && row.Capability == invocation.Version &&
        row.InputDigest == invocation.Input.Sha256 && row.Handler == invocation.Handler &&
        row.Mutation == invocation.Mutation && row.RequestFingerprint == dispatch.Fingerprint;

    private static Result<T> Denied<T>() => RuntimeErrors.Fail<T>("tool_dispatch_denied", ErrorKind.Forbidden);
}
