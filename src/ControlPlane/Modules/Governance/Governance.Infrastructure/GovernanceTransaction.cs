using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.ControlPlane.Governance.Domain;
using WionAgent.Persistence.PostgreSql.Entities;
using WionAgent.Persistence.PostgreSql.Tenancy;
using WionAgent.Persistence.PostgreSql.Writes;
using WionAgent.Runtime.Infrastructure;

namespace WionAgent.ControlPlane.Governance.Infrastructure;

public static class GovernanceTransaction
{
    public static Task<bool> LockAdminAsync(
        this GovernanceDbContext context,
        IDbContextTransaction transaction,
        string actor,
        CancellationToken cancellationToken,
        bool organizationOnly = false) =>
        DirectoryAuthorization.LockAdminAsync(
            Connection(context),
            Transaction(transaction),
            context.Scope.OrganizationId,
            organizationOnly ? Guid.Empty : context.Scope.ProjectId,
            actor,
            cancellationToken);

    public static Task LockProjectPolicyAsync(
        this GovernanceDbContext context,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken) =>
        DeclarativeTaskStore.LockProjectAsync(
            Connection(context), Transaction(transaction), context.Scope, true, cancellationToken);

    public static Task LockModelAsync(
        this GovernanceDbContext context,
        IDbContextTransaction transaction,
        Guid version,
        CancellationToken cancellationToken) =>
        ModelRegistry.LockAsync(Connection(context), Transaction(transaction), version, true, cancellationToken);

    internal static NpgsqlConnection Connection(GovernanceDbContext context) =>
        (NpgsqlConnection)context.Database.GetDbConnection();

    internal static NpgsqlTransaction Transaction(IDbContextTransaction transaction) =>
        (NpgsqlTransaction)transaction.GetDbTransaction();

    public static void Audit(
        this GovernanceDbContext context,
        string actor,
        string action,
        Guid target,
        long? revision = null)
    {
        context.Add(new AuditRow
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

    public static async Task<Result<Unit>> CommitAsync(
        this GovernanceDbContext context,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken,
        params string[] uniqueConstraints)
    {
        var saved = await context.SaveAsync(cancellationToken, uniqueConstraints);
        if (!saved.IsSuccess)
        {
            return saved;
        }

        await transaction.CommitAsync(cancellationToken);
        return saved;
    }

    public static async Task<Result<Unit>> SaveAsync(
        this GovernanceDbContext context,
        CancellationToken cancellationToken,
        params string[] uniqueConstraints)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return Result<Unit>.Success(default);
        }
        catch (DbUpdateConcurrencyException exception) when (exception.Entries.Count == 1 &&
            exception.Entries[0].Entity is ProjectSettingsRow or ProjectRolesRow or ServiceAccountsRow or
                PlatformModelCatalogRow or OrganizationModelAccessRow or ProjectModelAccessRow or MonthlyBudgetsRow or
                ToolPermissionsRow or TaskPermissionsRow or HttpConnectionsRow)
        {
            return Result<Unit>.Failure(GovernanceErrors.Conflict);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            SchemaName: "control" or "execution",
            ConstraintName: { } name
        } && uniqueConstraints.Contains(name, StringComparer.Ordinal))
        {
            return Result<Unit>.Failure(GovernanceErrors.Conflict);
        }
    }
}
