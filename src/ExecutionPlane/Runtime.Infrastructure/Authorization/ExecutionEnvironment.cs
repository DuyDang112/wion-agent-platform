using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions.Execution;
namespace WionAgent.Runtime.Infrastructure;

/// <summary>Trusted host configuration, never derived from task JSON or user prompt.</summary>
public sealed record ExecutionEnvironment(ProjectScope Scope, string Pool, string WorkerId, string Token)
{
    public static ExecutionEnvironment Load(string pool)
    {
        string? org = Environment.GetEnvironmentVariable("WION_ORG_ID"), project = Environment.GetEnvironmentVariable("WION_PROJECT_ID");
        var scope = new ProjectScope(org is null ? DefaultExecutionProfile.Project.OrganizationId : Guid.Parse(org),
            project is null ? DefaultExecutionProfile.Project.ProjectId : Guid.Parse(project));
        var token = Environment.GetEnvironmentVariable($"WION_{pool.ToUpperInvariant()}_TOKEN")
            ?? throw new InvalidOperationException($"Set WION_{pool.ToUpperInvariant()}_TOKEN.");
        if (token.Length < 24 || scope.OrganizationId == Guid.Empty || scope.ProjectId == Guid.Empty)
            throw new InvalidOperationException("Invalid trusted execution configuration.");
        return new(scope, pool, Environment.MachineName + ":" + Environment.ProcessId + ":" + Guid.NewGuid().ToString("N"), token);
    }
    public static string HashToken(string token) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));
}
