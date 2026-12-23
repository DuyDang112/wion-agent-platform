using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>
/// Reads the published snapshot for a live activity using its verified admission digest.
/// </summary>
internal interface IBoundPublishedExecutionReader
{
    const string AuthorityDenied = "activity_authority_denied";

    Task<Result<PublishedExecutionSnapshot>> ReadForRunAsync(
        NpgsqlConnection connection,
        ExecutionScope scope,
        CancellationToken ct);
}

internal sealed class BoundPublishedExecutionReader(
    PublishedCatalog catalog,
    RunActivityAuthorizer authority) : IBoundPublishedExecutionReader
{
    public async Task<Result<PublishedExecutionSnapshot>> ReadForRunAsync(
        NpgsqlConnection connection,
        ExecutionScope scope,
        CancellationToken ct)
    {
        if (!await authority.CheckDbAsync(connection, null, scope, ct))
        {
            return RuntimeErrors.Fail<PublishedExecutionSnapshot>(
                IBoundPublishedExecutionReader.AuthorityDenied,
                ErrorKind.Forbidden);
        }

        return await catalog
            .ReadForRunAsync(connection, null, scope, authority.ManifestDigest, ct);
    }
}
