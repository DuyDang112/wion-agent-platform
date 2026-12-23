using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Persistence.PostgreSql.Tenancy;
using WionAgent.Runtime.Infrastructure.Dynamic;

namespace WionAgent.ControlPlane.Deployment.Infrastructure;

public sealed class PublicationDatabase(
    NpgsqlDataSource source,
    ProjectScope scope)
{
    internal Task<NpgsqlConnection> OpenAsync(CancellationToken cancellationToken) =>
        ScopedPostgresConnection.OpenAsync(source, scope, cancellationToken);

    internal PublicationSession Use(
        NpgsqlConnection connection,
        NpgsqlTransaction transaction) => new(connection, transaction, scope);

    internal DefinitionPublisher Writer { get; } = new(source);
}

internal sealed class PublicationSession(
    NpgsqlConnection connection,
    NpgsqlTransaction transaction,
    ProjectScope scope)
{
    internal NpgsqlConnection Connection { get; } = connection;

    internal NpgsqlTransaction Transaction { get; } = transaction;

    internal ProjectScope Scope { get; } = scope;

    internal NpgsqlCommand Command(
        string sql,
        params (string Name, object Value)[] parameters)
    {
        var command = new NpgsqlCommand(sql, Connection, Transaction);
        command.Parameters.AddWithValue("org", Scope.OrganizationId);
        command.Parameters.AddWithValue("project", Scope.ProjectId);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        return command;
    }

    internal async Task AuditAsync(
        string actor,
        string action,
        Guid target,
        long? revision,
        CancellationToken cancellationToken)
    {
        await using var command = Command("""
            INSERT INTO control.audit(org,project,id,actor,action,target_id,revision)
            VALUES(@org,@project,@id,@actor,@action,@target,@revision)
            """, ("id", Guid.NewGuid()), ("actor", actor), ("action", action), ("target", target));
        command.Parameters.Add("revision", NpgsqlTypes.NpgsqlDbType.Bigint).Value = (object?)revision ?? DBNull.Value;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
