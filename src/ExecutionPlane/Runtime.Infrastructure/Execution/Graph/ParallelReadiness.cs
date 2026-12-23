using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure.Dynamic;

internal static class ParallelReadiness
{
    internal static CompiledNode? ForkForMember(CompiledWorkflowPlan plan, string id) =>
        plan.Nodes.SingleOrDefault(node => node.Type == "parallel" && node.Branches!.Contains(id, StringComparer.Ordinal));

    internal static bool Allows(CompiledWorkflowPlan plan, CompiledNode node, string? cursor) =>
        cursor == (ForkForMember(plan, node.Id)?.Next ?? node.Id);

    internal static CompiledNode ForkForJoin(CompiledWorkflowPlan plan, string join) =>
        plan.Nodes.Single(node => node.Type == "parallel" && node.Next == join);

    internal static async Task<bool> MatchesInputAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction,
        ExecutionScope scope,
        CompiledNode? fork,
        ArtifactReference input,
        CancellationToken ct) =>
        fork is null ||
        await ParallelActivation.ReadInputAsync(connection, transaction, scope, fork, ct) == input;
}
