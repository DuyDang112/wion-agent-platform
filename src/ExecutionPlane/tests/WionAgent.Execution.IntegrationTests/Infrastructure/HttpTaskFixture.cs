using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using WionAgent.Business.Sdk;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Infrastructure.Dynamic;
using WionAgent.Workflow.Definitions;
using WionAgent.Workflow.Planning.Tasks;
using Xunit;

namespace WionAgent.Execution.Tests.Infrastructure;

internal sealed record HttpTaskFixture(
    NpgsqlDataSource Admin,
    TestTenant Tenant,
    Guid ConnectionId,
    Guid ConnectionVersion,
    Guid TaskVersion,
    Guid Deployment)
{
    internal const string Input = """{"orderId":"ORD-1001"}""";
    private const string Schema = """{"type":"object","required":["orderId"],"properties":{"orderId":{"type":"string"}},"additionalProperties":false}""";

    internal static ProviderCredentialVault Vault(TestTenant tenant) =>
        new(Convert.ToBase64String(SHA256.HashData(tenant.Key)), "test-provider");

    internal static async Task<HttpTaskFixture> PublishAsync(
        NpgsqlDataSource admin,
        TestTenant tenant,
        string origin,
        bool oauth = false)
    {
        var configuration = new HttpConnectionDefinition
        {
            ApiVersion = HttpConnectionDefinition.Version1,
            Name = "task-erp",
            Version = 1,
            Kind = "http",
            Origin = origin,
            Authentication = oauth
                ? new()
                {
                    Type = "oauth2-client-credentials",
                    CredentialRef = "task-test",
                    Scopes = ["order.read"],
                    Audience = "orders"
                }
                : new()
                {
                    Type = "bearer",
                    CredentialRef = "task-test"
                },
            Operations = []
        };
        var operation = new HttpOperationDefinition
        {
            Name = "orders.reference",
            Version = 1,
            Method = "GET",
            PathTemplate = "/task/order-reference/{orderId}",
            RequiredPathParameters = ["orderId"],
            ReadOnly = true,
            TimeoutSeconds = 10,
            InputSchema = Schema,
            OutputSchema = Schema
        };

        return await PublishAsync(admin, tenant, configuration, operation);
    }

    private static async Task<HttpTaskFixture> PublishAsync(
        NpgsqlDataSource admin,
        TestTenant tenant,
        HttpConnectionDefinition configuration,
        HttpOperationDefinition operation)
    {
        var connectionId = Guid.NewGuid();
        var raw = DefinitionContent.Encode(configuration);
        var connectionVersion = DefinitionContent.Id(raw);
        var operationPin = new BoundHttpOperation(connectionVersion, configuration.Reference, operation);
        var definition = new TaskDefinition
        {
            ApiVersion = TaskDefinition.Version1,
            Kind = "http",
            Name = operation.Name,
            Version = 1,
            InputSchema = Schema,
            OutputSchema = Schema,
            Spec = new()
            {
                ConnectionRef = configuration.Reference,
                OperationRef = operation.Reference,
                PathParameters = new()
                {
                    ["orderId"] = "orderId"
                }
            }
        };
        var capability = TaskDefinitionCompiler.Normalize(definition, operationPin);
        var taskVersion = DefinitionContent.Pin(capability).Id;
        var workflow = new WorkflowBuilder("orders.http-phase-test", 1, Schema, "lookup")
            .Budget(0, 0)
            .Task("lookup", definition.Reference, "input", "end")
            .End("end", "lookup", "completed")
            .Build();

        await using var connection = await Db.OpenAsync(admin, tenant.Scope, default);
        await using var tx = await connection.BeginTransactionAsync();
        await DeclarativeTaskStore.LockProjectAsync(connection, tx, tenant.Scope, true, default);
        await DefinitionPublisher.PublishCapabilityInTransactionAsync(connection, tx, tenant.Scope, capability, default);
        await InsertVersionsAsync(connection, tx, tenant, connectionId, raw, operationPin, taskVersion, definition);

        var seed = new HttpTaskFixture(admin, tenant, connectionId, connectionVersion, taskVersion, Guid.Empty);
        var oauth = configuration.Authentication.Type == "oauth2-client-credentials";
        await seed.RotateAsync(connection, tx, ExecutionFixture.TaskConnectorToken, oauth ? "test-client" : null, 2);
        var deployment = await new DefinitionPublisher(admin).PublishInTransactionAsync(
            connection, tx, tenant.Scope, workflow, [capability], "mock", default);
        await tx.CommitAsync();
        return seed with
        {
            Deployment = deployment
        };
    }

    private static async Task InsertVersionsAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction tx,
        TestTenant tenant,
        Guid connectionId,
        string raw,
        BoundHttpOperation operation,
        Guid taskVersion,
        TaskDefinition definition)
    {
        var op = operation.Pin();
        await using var cmd = Db.Command(connection, tx, tenant.Scope, Guid.Empty, """
            INSERT INTO execution.http_connections(org,project,id,name) VALUES(@org,@project,@connection,'task-erp');
            INSERT INTO execution.http_connection_versions(org,project,version_id,connection_id,version,digest,canonical_json)
                VALUES(@org,@project,@connection_version,@connection,1,@connection_digest,@connection_json);
            INSERT INTO execution.http_operation_versions(org,project,version_id,connection_version,name,version,digest,canonical_json)
                VALUES(@org,@project,@operation,@connection_version,@name,1,@operation_digest,@operation_json);
            INSERT INTO control.drafts(org,project,id,kind,name,body,published_revision)
                VALUES(@org,@project,@draft,'task',@name,@body,1);
            INSERT INTO execution.task_versions(org,project,capability_version,task_id,draft_revision,kind,connection_version,operation_version)
                VALUES(@org,@project,@task,@draft,1,'http',@connection_version,@operation);
            INSERT INTO execution.task_permissions(org,project,capability_version,enabled,revision)
                VALUES(@org,@project,@task,true,2);
            """,
            ("connection", connectionId),
            ("connection_version", operation.ConnectionVersionId),
            ("connection_digest", DefinitionContent.Digest(raw)),
            ("connection_json", raw),
            ("operation", op.Id),
            ("operation_digest", op.Digest),
            ("operation_json", DefinitionContent.Encode(operation)),
            ("name", definition.Name),
            ("draft", Guid.NewGuid()),
            ("body", JsonSerializer.Serialize(definition)),
            ("task", taskVersion));
        await cmd.ExecuteNonQueryAsync();
    }

    internal async Task RotateAsync(string secret, string? clientId = null)
    {
        await using var connection = await Db.OpenAsync(Admin, Tenant.Scope, default);
        await using var tx = await connection.BeginTransactionAsync();
        await DeclarativeTaskStore.LockProjectAsync(connection, tx, Tenant.Scope, true, default);
        await RotateAsync(connection, tx, secret, clientId, 3);
        await tx.CommitAsync();
    }

    private async Task RotateAsync(NpgsqlConnection connection, NpgsqlTransaction tx, string secret, string? clientId, long revision)
    {
        using var vault = Vault(Tenant);
        var aad = HttpTaskTrust.CredentialAad(Tenant.Scope, ConnectionId, ConnectionVersion, revision, vault.KeyId);
        var cipher = vault.EncryptBound(aad, JsonSerializer.Serialize(new HttpTaskCredential(secret, clientId)));
        await using var cmd = Db.Command(connection, tx, Tenant.Scope, Guid.Empty, """
            UPDATE execution.http_connections SET credential_version=@version, credential_revision=@revision,
                credential_key=@key, credential_cipher=@cipher, revision=@revision
            WHERE org=@org AND project=@project AND id=@id AND revision=@expected
            """,
            ("version", ConnectionVersion),
            ("revision", revision),
            ("key", vault.KeyId),
            ("cipher", cipher),
            ("id", ConnectionId),
            ("expected", revision - 1));
        Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
    }

    internal async Task RevokeAsync()
    {
        await using var connection = await Db.OpenAsync(Admin, Tenant.Scope, default);
        await using var tx = await connection.BeginTransactionAsync();
        await DeclarativeTaskStore.LockProjectAsync(connection, tx, Tenant.Scope, true, default);
        await using var cmd = Db.Command(connection, tx, Tenant.Scope, Guid.Empty, """
            UPDATE execution.task_permissions SET enabled=false, revision=revision+1
            WHERE org=@org AND project=@project AND capability_version=@version
            """,
            ("version", TaskVersion));
        Assert.Equal(1, await cmd.ExecuteNonQueryAsync());
        await tx.CommitAsync();
    }
}
