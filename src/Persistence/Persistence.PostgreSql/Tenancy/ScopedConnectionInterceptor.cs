using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;

namespace WionAgent.Persistence.PostgreSql.Tenancy;

internal sealed class ScopedConnectionInterceptor(ProjectScope scope) : DbConnectionInterceptor
{
    public override InterceptionResult ConnectionOpening(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result) =>
        throw new InvalidOperationException("Scoped EF operations must open the connection asynchronously.");

    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        try
        {
            await ScopedPostgresConnection.BindAsync(
                (NpgsqlConnection)connection,
                scope.OrganizationId,
                scope.ProjectId,
                cancellationToken);
        }
        catch
        {
            await connection.CloseAsync();
            throw;
        }
    }
}
