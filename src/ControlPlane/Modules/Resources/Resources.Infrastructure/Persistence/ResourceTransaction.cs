using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Resources.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Resources.Infrastructure;

public static class ResourceTransaction
{
    public static Task<bool> LockAdminAsync(
        this ResourcesDbContext context,
        IDbContextTransaction transaction,
        IResourceAdministration administration,
        string actor,
        CancellationToken cancellationToken) =>
        administration.LockAdminAsync(
            context.Database.GetDbConnection(),
            transaction.GetDbTransaction(),
            context.Scope,
            actor,
            cancellationToken);

    public static Task LockProjectAsync(
        this ResourcesDbContext context,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken) =>
        DeclarativeTaskStore.LockProjectAsync(
            (NpgsqlConnection)context.Database.GetDbConnection(),
            (NpgsqlTransaction)transaction.GetDbTransaction(),
            context.Scope,
            true,
            cancellationToken);

    public static Task LockModelAsync(
        this ResourcesDbContext context,
        IDbContextTransaction transaction,
        Guid version,
        CancellationToken cancellationToken) =>
        ModelRegistry.LockAsync(
            (NpgsqlConnection)context.Database.GetDbConnection(),
            (NpgsqlTransaction)transaction.GetDbTransaction(),
            version,
            exclusive: true,
            cancellationToken);

    public static void AppendAudit(
        this ResourcesDbContext context,
        string actor,
        string action,
        Guid target,
        long? revision = null)
    {
        context.Set<AuditRow>().Add(new AuditRow
        {
            Org = context.Scope.OrganizationId,
            Project = context.Scope.ProjectId,
            Id = Guid.NewGuid(),
            Actor = actor,
            Action = action,
            TargetId = target,
            Revision = revision
        });
    }

    public static async Task<Result<Unit>> CommitResourceAsync(
        this ResourcesDbContext context,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken,
        params string[] uniquenessConstraints)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Result<Unit>.Success(default);
        }
        catch (DbUpdateConcurrencyException exception)
            when (exception.Entries.Count == 1 && exception.Entries[0].Entity is
                HttpConnectionsRow or McpConnectionsRow or OrganizationModelProvidersRow)
        {
            return Result<Unit>.Failure(ResourceRevision.Conflict);
        }
        catch (DbUpdateException exception) when (IsUniqueConflict(exception, uniquenessConstraints))
        {
            return Result<Unit>.Failure(ResourceRevision.Conflict);
        }
    }

    public static bool IsUniqueConflict(
        DbUpdateException exception,
        params string[] constraints) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            SchemaName: "execution",
            ConstraintName: { } constraint
        } && constraints.Contains(constraint, StringComparer.Ordinal);
}
