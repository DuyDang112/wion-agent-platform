using Npgsql;

namespace WionAgent.Runtime.Infrastructure;

/// <summary>Opt-in fail-fast guard. Not a substitute for network policy, workload identity or secret manager.</summary>
public static class ProductionConfiguration
{
    public static bool Enabled => Environment.GetEnvironmentVariable("WION_PRODUCTION") == "true";

    public static void ValidateDatabase(string connectionString)
    {
        if (!Enabled) return;
        var db = new NpgsqlConnectionStringBuilder(connectionString);
        if (db.SslMode != SslMode.VerifyFull || string.IsNullOrWhiteSpace(db.Host) ||
            db.Password is "wion-runtime-local" or "wion-control-local" or "wion-local-only")
            throw new InvalidOperationException("Production requires verified database TLS and non-demo credentials.");
    }

    public static void ValidateHost(string pool)
    {
        if (!Enabled) return;
        var token = Environment.GetEnvironmentVariable($"WION_{pool.ToUpperInvariant()}_TOKEN");
        if (token is not { Length: >= 32 } || token.StartsWith("local-", StringComparison.Ordinal) ||
            Environment.GetEnvironmentVariable("WION_WORKER_MODE") != "shared" ||
            Environment.GetEnvironmentVariable("WION_ALLOW_LOCAL_HTTP") == "true" ||
            Environment.GetEnvironmentVariable("WION_MCP_ALLOW_LOOPBACK_HTTP") == "true" ||
            Environment.GetEnvironmentVariable("WION_ALLOW_SHARED_OPENAI_KEY") == "true" ||
            Environment.GetEnvironmentVariable("WION_ADMIN_CONNECTION") is { Length: > 0 } ||
            Environment.GetEnvironmentVariable("WION_CREDENTIAL_KEY_BASE64") == "ICEiIyQlJicoKSorLC0uLzAxMjM0NTY3ODk6Ozw9Pj8=" ||
            Environment.GetEnvironmentVariable("WION_ARTIFACT_KEY_BASE64") == "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=")
            throw new InvalidOperationException("Production host contains unsafe or demo configuration.");
        if (pool != "operator" && Environment.GetEnvironmentVariable("TEMPORAL_TLS") != "true")
            throw new InvalidOperationException("Production workers require verified Temporal TLS.");
    }
}
