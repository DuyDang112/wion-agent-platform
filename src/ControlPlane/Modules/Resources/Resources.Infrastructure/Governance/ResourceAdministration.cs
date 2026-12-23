using System.Data.Common;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Tenancy;

namespace WionAgent.ControlPlane.Resources.Infrastructure;

internal sealed class ResourceAdministration : IResourceAdministration
{
    public Task<bool> LockAdminAsync(
        DbConnection connection,
        DbTransaction transaction,
        ProjectScope scope,
        string actor,
        CancellationToken cancellationToken) =>
        DirectoryAuthorization.LockAdminAsync(
            (NpgsqlConnection)connection,
            (NpgsqlTransaction)transaction,
            scope.OrganizationId,
            scope.ProjectId,
            actor,
            cancellationToken);
}
