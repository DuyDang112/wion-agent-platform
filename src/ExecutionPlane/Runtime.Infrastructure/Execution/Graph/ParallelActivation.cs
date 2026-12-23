using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Dynamic;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

/// <summary>Durable evidence of entry into a pinned parallel region, written with the cursor transition.</summary>
internal static class ParallelActivation
{
    internal static CompiledNode? ForkAt(CompiledWorkflowPlan plan, string? nodeId) =>
        nodeId is not null &&
        DynamicExecution.Node(plan, nodeId) is { Type: "parallel" } fork ? fork : null;

    internal static async Task WriteAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ProjectScope project,
        Guid runId,
        CompiledNode fork,
        string? predecessor,
        ArtifactReference input,
        CancellationToken ct)
    {
        await using var command = Db.Command(connection, transaction, project, runId, """
            INSERT INTO execution.parallel_activations(org,project,run_id,fork_id,join_id,predecessor_id,input_ref)
            VALUES(@org,@project,@run,@fork,@join,NULLIF(@predecessor,''),@input)
            """,
            ("fork", fork.Id),
            ("join", fork.Next!),
            ("predecessor", predecessor ?? ""),
            ("input", PublishedCatalog.Encode(input)));
        await command.ExecuteNonQueryAsync(ct);
    }

    internal static async Task<ArtifactReference?> ReadInputAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ExecutionScope scope,
        CompiledNode fork,
        CancellationToken ct)
    {
        await using var command = Db.Command(connection, transaction, scope, """
            SELECT input_ref FROM execution.parallel_activations
            WHERE org=@org AND project=@project AND run_id=@run AND fork_id=@fork AND join_id=@join
            """,
            ("fork", fork.Id),
            ("join", fork.Next!));
        return await command.ExecuteScalarAsync(ct) is string json
            ? JsonSerializer.Deserialize<ArtifactReference>(json)
            : null;
    }
}
