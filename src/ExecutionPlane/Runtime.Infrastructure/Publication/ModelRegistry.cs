using System.Text.Json;
using Npgsql;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;
using WionAgent.Runtime.Abstractions.Execution;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Versioned rate cards for supported adapter contracts. Arbitrary provider URLs/models are not admitted.</summary>
public static class ModelRegistry
{
    public static (Guid Id, PublishedModelSpec Model, ModelCostQuote Price)? Build(string provider,
        decimal inputPerToken, decimal outputPerToken, decimal cachedPerToken, string? modelName = null)
    {
        var defaults = provider switch
        {
            "mock" => DefaultExecutionProfile.Quote,
            "openai" => DemoPublisher.RealQuote,
            "anthropic" => new ModelCostQuote(Guid.Empty, 200_000, 512, 0, 0),
            "local" => new ModelCostQuote(Guid.Empty, 32_768, 512, 0, 0),
            _ => null
        };
        var name = provider switch
        {
            "mock" => DefaultExecutionProfile.ModelName,
            "openai" => modelName ?? DefaultExecutionProfile.RealModelName,
            _ => modelName
        };
        if (name is not { Length: >= 1 and <= 128 } ||
            name.Contains("://", StringComparison.Ordinal) || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or ':' or '/') ||
            modelName is not null && modelName != name ||
            provider == "openai" && (!name.StartsWith("gpt-", StringComparison.Ordinal) ||
                !System.Text.RegularExpressions.Regex.IsMatch(name, @"-\d{4}-\d{2}-\d{2}$")) ||
            provider == "anthropic" && (!name.StartsWith("claude-", StringComparison.Ordinal) || !System.Text.RegularExpressions.Regex.IsMatch(name, @"-\d{8}$")))
            return null;
        if (defaults is null || inputPerToken is < 0 or > .001m || outputPerToken is < 0 or > .001m ||
            cachedPerToken < 0 || cachedPerToken > inputPerToken ||
            decimal.Round(inputPerToken, 12) != inputPerToken || decimal.Round(outputPerToken, 12) != outputPerToken ||
            decimal.Round(cachedPerToken, 12) != cachedPerToken ||
            (provider is "openai" or "anthropic") && (inputPerToken == 0 || outputPerToken == 0) ||
            provider == "anthropic" && cachedPerToken != inputPerToken ||
            provider == "openai" && name == DefaultExecutionProfile.RealModelName && (inputPerToken < defaults.InputUsdPerToken ||
                outputPerToken < defaults.OutputUsdPerToken || cachedPerToken < defaults.CachedInputUsdPerToken.GetValueOrDefault()))
            return null;
        var raw = new ModelCostQuote(Guid.Empty, defaults.MaxInputTokens, defaults.MaxOutputTokens, inputPerToken, outputPerToken)
        { CachedInputUsdPerToken = cachedPerToken };
        var price = raw with { PriceVersionId = DefinitionContent.Id(PublishedCatalog.Encode(raw)) };
        var model = new PublishedModelSpec(provider, name,
            defaults.MaxOutputTokens, price.PriceVersionId);
        return (DefinitionContent.Id(PublishedCatalog.Encode(model)), model, price);
    }

    internal static bool Valid(Guid id, PublishedModelSpec model, ModelCostQuote price)
    {
        if (id == DefaultExecutionProfile.Model)
            return model == new PublishedModelSpec("mock", DefaultExecutionProfile.ModelName, DefaultExecutionProfile.OutputTokens, DefaultExecutionProfile.Price)
                && price == DefaultExecutionProfile.Quote;
        if (id == DefaultExecutionProfile.RealModel)
            return model == new PublishedModelSpec("openai", DefaultExecutionProfile.RealModelName, DefaultExecutionProfile.RealOutputTokens, DefaultExecutionProfile.RealPrice)
                && price == DemoPublisher.RealQuote;
        if (price.CachedInputUsdPerToken is not { } cached) return false;
        var rebuilt = Build(model.Provider, price.InputUsdPerToken, price.OutputUsdPerToken, cached, model.Model);
        return rebuilt is { } x && x.Id == id && model == x.Model && price == x.Price;
    }

    // Writers take the exclusive lock with the same model key. Transactional admission,
    // publish and claim hold a shared lock until commit. No lock spans a provider RPC.
    public static async Task LockAsync(NpgsqlConnection c, NpgsqlTransaction tx, Guid id,
        bool exclusive, CancellationToken ct)
    {
        var function = exclusive ? "pg_advisory_xact_lock" : "pg_advisory_xact_lock_shared";
        await using var cmd = new NpgsqlCommand($"SELECT {function}(hashtextextended(@id::text,2020))", c, tx);
        cmd.Parameters.AddWithValue("id", id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public static async Task<bool> EnabledAsync(NpgsqlConnection c, NpgsqlTransaction? tx, ProjectScope scope, Guid id, CancellationToken ct)
    {
        if (tx is not null) await LockAsync(c, tx, id, exclusive: false, ct);
        await using var cmd = Db.Command(c, tx, scope, Guid.Empty, """
            SELECT EXISTS(
                SELECT 1 FROM execution.project_model_access p
                JOIN execution.organization_model_access o USING(org,model_version)
                JOIN execution.platform_model_catalog m USING(model_version,price_version)
                WHERE p.org=@org AND p.project=@project AND p.model_version=@id
                    AND p.enabled AND o.enabled AND m.enabled)
            """, ("id", id));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    internal static async Task<bool> ProviderEnabledAsync(NpgsqlConnection c, NpgsqlTransaction tx,
        ProjectScope scope, string provider, CancellationToken ct)
    {
        await using var cmd = Db.Command(c, tx, scope, Guid.Empty, """
            SELECT EXISTS(SELECT 1 FROM execution.organization_model_providers
            WHERE org=@org AND provider=@provider AND enabled AND (provider='mock' OR encrypted IS NOT NULL))
            """, ("provider", provider));
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public static async Task<bool> EnabledAsync(NpgsqlDataSource db, ProjectScope scope, Guid id, CancellationToken ct)
    {
        await using var c = await Db.OpenAsync(db, scope, ct);
        return await EnabledAsync(c, null, scope, id, ct);
    }

    public static async Task<(PublishedModelSpec Model, ModelCostQuote Price)?> ReadAsync(NpgsqlConnection c, NpgsqlTransaction tx,
        ProjectScope scope, Guid id, CancellationToken ct)
    {
        if (!await EnabledAsync(c, tx, scope, id, ct)) return null;
        await using var cmd = Db.Command(c, tx, scope, Guid.Empty, """
            SELECT m.canonical_json,m.digest,p.canonical_json,p.digest
            FROM execution.project_model_access r
            JOIN execution.platform_model_catalog c ON c.model_version=r.model_version AND c.price_version=r.price_version
            JOIN execution.published_versions m ON m.org=r.org AND m.project=r.project AND m.version_id=r.model_version AND m.kind='model'
            JOIN execution.published_versions p ON p.org=r.org AND p.project=r.project AND p.version_id=r.price_version AND p.kind='price'
            WHERE r.org=@org AND r.project=@project AND r.model_version=@id AND r.enabled
              AND c.model_digest=m.digest AND c.price_digest=p.digest
              AND c.model_json=m.canonical_json AND c.price_json=p.canonical_json
            """, ("id", id));
        await using var row = await cmd.ExecuteReaderAsync(ct);
        if (!await row.ReadAsync(ct)) return null;
        var m = row.GetString(0); var p = row.GetString(2);
        if (PublishedCatalog.Digest(m) != row.GetString(1) || PublishedCatalog.Digest(p) != row.GetString(3)) return null;
        try
        {
            var model = JsonSerializer.Deserialize<PublishedModelSpec>(m);
            var price = JsonSerializer.Deserialize<ModelCostQuote>(p);
            return model is not null && price is not null && PublishedCatalog.Encode(model) == m &&
                PublishedCatalog.Encode(price) == p && Valid(id, model, price) ? (model, price) : null;
        }
        catch (JsonException) { return null; }
    }
}
