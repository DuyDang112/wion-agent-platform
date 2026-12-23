using WionAgent.BuildingBlocks.Domain;
namespace WionAgent.Runtime.Infrastructure;

/// <summary>Trusted host configuration, never derived from task JSON or user prompt.</summary>
public sealed record ExecutionEnvironment(ProjectScope Scope, string Pool, string WorkerId, string Token)
{
    public static ExecutionEnvironment Load(string pool, bool requireScope = false)
    {
        string? org = Environment.GetEnvironmentVariable("WION_ORG_ID");
        string? project = Environment.GetEnvironmentVariable("WION_PROJECT_ID");
        var scope = new ProjectScope(Guid.Empty, Guid.Empty);
        if (requireScope || Environment.GetEnvironmentVariable("WION_WORKER_MODE") == "dedicated" ||
            org is not null || project is not null)
        {
            if (!Guid.TryParse(org, out var orgId) || !Guid.TryParse(project, out var projectId) ||
                orgId == Guid.Empty || projectId == Guid.Empty)
                throw new InvalidOperationException("Set WION_ORG_ID and WION_PROJECT_ID to a valid project scope.");
            scope = new(orgId, projectId);
        }
        var tokenSetting = $"WION_{pool.ToUpperInvariant()}_TOKEN";
        var token = Environment.GetEnvironmentVariable(tokenSetting)
            ?? throw new InvalidOperationException($"Set {tokenSetting}.");
        if (token.Length < 24)
            throw new InvalidOperationException("Invalid trusted execution configuration.");
        return new(scope, pool, Environment.MachineName + ":" + Environment.ProcessId + ":" + Guid.NewGuid().ToString("N"), token);
    }
    public static string HashToken(string token) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
}
