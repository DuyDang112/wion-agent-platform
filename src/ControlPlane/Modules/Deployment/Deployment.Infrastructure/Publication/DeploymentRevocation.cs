using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Deployment.Infrastructure;

public sealed class DeploymentRevocation(PublicationDatabase database)
{
    public async Task<Result<Unit>> RevokeAsync(
        Guid id,
        PublicationActor actor,
        CancellationToken cancellationToken)
    {
        if (id == Guid.Empty || BootstrapProviderProfiles.IsProfile(id))
        {
            return Result<Unit>.Failure(PublicationErrors.Invalid);
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var session = database.Use(connection, transaction);
        if (!await PublicationAuthority.LockAsync(session, actor, cancellationToken))
        {
            return Result<Unit>.Failure(PublicationErrors.Denied);
        }

        await using var update = session.Command("""
            UPDATE execution.deployment_access SET enabled=false
            WHERE org=@org AND project=@project AND deployment_id=@id AND enabled RETURNING 1
            """, ("id", id));
        if (await update.ExecuteScalarAsync(cancellationToken) is null)
        {
            await using var check = session.Command("""
                SELECT EXISTS(SELECT 1 FROM execution.deployment_access
                    WHERE org=@org AND project=@project AND deployment_id=@id AND NOT enabled)
                """, ("id", id));
            return (bool?)await check.ExecuteScalarAsync(cancellationToken) == true
                ? Result<Unit>.Success(default)
                : Result<Unit>.Failure(new("resource_not_found", "Deployment missing.", ErrorKind.NotFound));
        }

        await session.AuditAsync(actor.Subject, "deployment.revoked", id, null, cancellationToken);
        if (!await PublicationAuthority.StillAllowsAsync(session, actor, cancellationToken))
        {
            return Result<Unit>.Failure(PublicationErrors.Denied);
        }

        await transaction.CommitAsync(cancellationToken);
        return Result<Unit>.Success(default);
    }
}
