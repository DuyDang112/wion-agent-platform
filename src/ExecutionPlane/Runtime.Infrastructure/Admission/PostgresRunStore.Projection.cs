using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Workflow.Definitions;
using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;

namespace WionAgent.Runtime.Infrastructure;

public sealed partial class PostgresRunStore
{
    public async Task<RunSnapshot?> InspectAsync(Guid run, CancellationToken ct)
    {
        var project = environment.Scope;
        await using var c = await Db.OpenAsync(db, project, ct);
        if (!await auth.CredentialAsync(c, null, project, "operator", ct)) return null;
        await using var cmd = Db.Command(c, null, project, run, """
            SELECT r.status,r.budget_limit,r.reserved_usd,r.spent_usd,r.blocked,r.result_json,
            (SELECT count(*) FROM execution.model_calls m WHERE m.org=r.org AND m.project=r.project AND m.run_id=r.run_id),
            r.temporal_run_id,r.revision
            FROM execution.runs r WHERE r.org=@org AND r.project=@project AND r.run_id=@run
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new RunSnapshot(run, r.GetString(0), r.GetDecimal(1), r.GetDecimal(2), r.GetDecimal(3), r.GetBoolean(4),
            r.IsDBNull(5) ? null : JsonSerializer.Deserialize<WorkflowExecutionResult>(r.GetString(5)), r.GetInt64(6))
        { TemporalRunId = r.IsDBNull(7) ? null : r.GetString(7), Revision = r.GetInt64(8) } : null;
    }
    public async Task<string?> ReadAcceptedAsync(Guid run, ArtifactReference output, CancellationToken ct)
    {
        var snapshot = await InspectAsync(run, ct);
        if (snapshot?.Status != "completed" || snapshot.Result?.Output != output) return null;
        await using var c = await Db.OpenAsync(db, environment.Scope, ct);
        var stored = await PostgresJsonArtifacts.GetAsync(crypto, c, null, environment.Scope, run, output.ArtifactId, ct);
        return stored is { } row && row.Reference == output && row.Kind is "candidate" or "tool_output" or "mapped_output" ? row.Json : null;
    }
}
