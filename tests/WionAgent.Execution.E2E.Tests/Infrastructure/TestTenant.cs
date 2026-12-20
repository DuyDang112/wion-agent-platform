using System.Security.Cryptography;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Infrastructure;
using WionAgent.Runtime.Infrastructure.Dynamic;

namespace WionAgent.Execution.E2E.Tests.Infrastructure;

public sealed class TestTenant : IDisposable
{
    internal ProjectScope Scope { get; } = new(Guid.NewGuid(), Guid.NewGuid());
    internal byte[] Key { get; } = RandomNumberGenerator.GetBytes(32);
    internal Dictionary<string, string> Tokens { get; } = new[] {"workflow","activity","agent","tool","operator","dispatch"}
        .ToDictionary(pool => pool, _ => Guid.NewGuid().ToString("N"));
    internal PublishedCatalog Catalog { get; }
    internal NpgsqlDataSource Db { get; }
    internal ArtifactCrypto Crypto { get; }
    internal PostgresRunStore Runs { get; }
    internal ApprovalCommandStore Approvals { get; }
    internal StepProjectionReader Steps { get; }

    internal TestTenant(NpgsqlDataSource db)
    {
        Db = db;
        Crypto = new("e2e", new Dictionary<string, byte[]> { ["e2e"] = Key });
        Catalog = new(db, new PublishedSnapshotCache());
        var op = EnvironmentFor("operator");
        var auth = new RunActivityAuthorizer(db, op, Catalog);
        Runs = new(db, Crypto, Catalog, auth, op);
        Approvals = new(db, op, auth);
        Steps = new(db, op, auth);
    }

    internal ExecutionEnvironment EnvironmentFor(string pool) => new(Scope, pool,
        Guid.NewGuid().ToString("N"), Tokens[pool]);

    public void Dispose()
    {
        Crypto.Dispose();
        CryptographicOperations.ZeroMemory(Key);
    }
}
