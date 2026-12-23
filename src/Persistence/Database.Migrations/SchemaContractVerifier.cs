using Npgsql;

namespace WionAgent.Database.Migrations;

internal static class SchemaContractVerifier
{
    internal static readonly SchemaContract Empty = Load("Empty");
    internal static readonly SchemaContract Legacy = Load("Legacy001To008");
    internal static readonly SchemaContract Baseline = Load("InitialPlatformBaseline");
    internal static readonly SchemaContract ParallelActivations = Load("ParallelActivations");
    private static readonly string CatalogSql = ReadResource("Sql.SchemaContract.sql");

    internal static async Task<SchemaContract> ReadAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand(CatalogSql, connection, transaction);
        await using var rows = await command.ExecuteReaderAsync(ct);
        var fingerprints = new Dictionary<string, string>(StringComparer.Ordinal);
        while (await rows.ReadAsync(ct))
            fingerprints.Add(rows.GetString(0), rows.GetString(1));
        return new(fingerprints);
    }

    internal static async Task VerifyReferenceDataAsync(
        NpgsqlConnection connection, NpgsqlTransaction transaction, bool fresh, bool verifyPublishedContent, CancellationToken ct)
    {
        const string catalog = """
            WITH required(model_version, price_version, model_digest, price_digest) AS (
                VALUES
                  ('50000000-0000-4000-8000-000000000001'::uuid, '60000000-0000-4000-8000-000000000001'::uuid,
                   '01a04bc8518edbf93940777f3f5fca173e9bc3004b4d60c6c2e7c711ef6c6cd7', '9de9b7d686d4db6d6ccaa01ad84647e88f1c9f2e668d7839f58da9f36ef3a2cb'),
                  ('50000000-0000-4000-8000-000000000002'::uuid, '60000000-0000-4000-8000-000000000002'::uuid,
                   '95a2099f8827d17d07e010dd85de696233a3390e4502b2996f5ec8b282885ff9', '6b00570b3ce19e03957d54d6d5001c15e417a69fe8910bbdaaad5b60d4a78c30')
            )
            SELECT count(*) = 2 FROM required r JOIN execution.platform_model_catalog c
                USING (model_version, price_version, model_digest, price_digest)
            WHERE c.model_digest = encode(sha256(convert_to(c.model_json, 'UTF8')), 'hex')
              AND c.price_digest = encode(sha256(convert_to(c.price_json, 'UTF8')), 'hex')
              AND (NOT @fresh OR (c.enabled AND c.revision = 1))
              AND (SELECT count(*) = 4 FROM execution.worker_pool_topology
                   WHERE pool IN ('agent','dispatch','operator','task') AND (NOT @fresh OR shard_count = 1));
            """;
        await using var check = new NpgsqlCommand(catalog, connection, transaction);
        check.Parameters.AddWithValue("fresh", fresh);
        if (await check.ExecuteScalarAsync(ct) is not true)
            throw new MigrationRejectedException("Built-in model, price or worker topology reference data differs.");

        if (verifyPublishedContent)
        {
            const string published = """
                SELECT NOT EXISTS (SELECT FROM execution.published_versions
                    WHERE digest <> encode(sha256(convert_to(canonical_json, 'UTF8')), 'hex'))
                   AND NOT EXISTS (SELECT FROM execution.deployments
                    WHERE digest <> encode(sha256(convert_to(canonical_json, 'UTF8')), 'hex'));
                """;
            await using var checkPublished = new NpgsqlCommand(published, connection, transaction);
            if (await checkPublished.ExecuteScalarAsync(ct) is not true)
                throw new MigrationRejectedException("Stored publication or deployment digests differ from their canonical bytes.");
        }
    }

    internal static SchemaContract Load(string name)
    {
        var lines = ReadResource($"Sql.Contracts.{name}.txt").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var fingerprints = lines.Select(line => line.TrimEnd('\r').Split('|')).ToDictionary(
            parts => parts[0], parts => parts[1], StringComparer.Ordinal);
        return new(fingerprints);
    }

    private static string ReadResource(string name)
    {
        using var stream = typeof(SchemaContractVerifier).Assembly.GetManifestResourceStream(
            $"WionAgent.Database.Migrations.{name}") ?? throw new InvalidOperationException("Missing schema contract resource.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

internal sealed class SchemaContract(IReadOnlyDictionary<string, string> fingerprints)
{
    internal bool Matches(SchemaContract expected) => Differences(expected).Length == 0;

    internal void Require(SchemaContract expected)
    {
        var differences = Differences(expected);
        if (differences.Length > 0)
            throw new MigrationRejectedException($"Unrecognized schema contract. Differing catalog groups: {string.Join(", ", differences)}.");
    }

    private string[] Differences(SchemaContract expected) => fingerprints.Keys
        .Union(expected.Fingerprints.Keys, StringComparer.Ordinal)
        .Where(key => fingerprints.GetValueOrDefault(key) != expected.Fingerprints.GetValueOrDefault(key))
        .Order(StringComparer.Ordinal)
        .ToArray();

    private IReadOnlyDictionary<string, string> Fingerprints => fingerprints;
}
