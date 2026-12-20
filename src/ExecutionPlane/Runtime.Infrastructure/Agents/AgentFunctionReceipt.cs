using Npgsql;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Infrastructure;

internal static class AgentFunctionReceipt
{
    internal static async Task<bool> HasIntentAsync(ArtifactCrypto crypto, NpgsqlConnection c,
        NpgsqlTransaction tx, ExecutionScope scope, CancellationToken ct)
    {
        var first = await PostgresModelCallStore.ReadRowAsync(c, tx, scope, ExecutionIdentity.Call(scope), ct);
        if (first?.Receipt is not { State: ModelCallState.Succeeded, Result.Output: { } output } ||
            output.ArtifactId != ExecutionIdentity.ModelOutput(scope)) return false;
        var candidate = await PostgresJsonArtifacts.GetAsync(crypto, c, tx, scope.Project, scope.RunId, output.ArtifactId, ct);
        return candidate is { Kind: "candidate" } && candidate.Value.Reference == output &&
            AgentFunctionIntent.IsValid(candidate.Value.Json);
    }
}
