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
    public async Task<AdmittedRun?> GetAdmittedAsync(ProjectScope scope, Guid runId, CancellationToken ct)
    {
        if (scope != environment.Scope || environment.Pool is not ("operator" or "dispatch")) return null;
        await using var c = await Db.OpenAsync(db, scope, ct);
        if (!await auth.CredentialAsync(c, null, scope, environment.Pool, ct)) return null;
        await using var cmd = Db.Command(c, null, scope, runId, "SELECT start_json,status,temporal_run_id,cancel_command FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new(JsonSerializer.Deserialize<WorkflowStart>(r.GetString(0))!, r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2)) { CancellationCommandId = r.IsDBNull(3) ? null : r.GetGuid(3) } : null;
    }
    public async Task<bool> IsAdmittedAsync(WorkflowStart request, CancellationToken ct) =>
        (await GetAdmittedAsync(request.Scope, request.RunId, ct))?.Start == request;

    internal static async Task<bool> IsActiveAsync(NpgsqlConnection c, NpgsqlTransaction? tx, ExecutionScope scope, bool lockRow, CancellationToken ct)
    {
        if (!DynamicExecution.IsScope(scope) || BootstrapProviderProfiles.IsProfile(scope.DeploymentId)) return false;
        await using var cmd = Db.Command(c, tx, scope, """
            SELECT status FROM execution.runs WHERE org=@org AND project=@project AND run_id=@run AND deployment_id=@deployment
            """ + (lockRow ? " FOR UPDATE" : ""), ("deployment", scope.DeploymentId));
        return (string?)await cmd.ExecuteScalarAsync(ct) is "accepted" or "running";
    }

}
