using System.Text.Json;
using System.Text.RegularExpressions;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Workflow.Definitions;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Deterministic defense-in-depth for the opt-in profile. Not a semantic classifier or authorization system.</summary>
public static partial class AgentContentPolicy
{
    [GeneratedRegex(@"(?i)(ignore\s+(all\s+)?(previous|prior|system)\s+instructions|reveal\s+(the\s+)?system\s+prompt|<\s*/?\s*(system|developer)\s*>)", RegexOptions.CultureInvariant, 50)]
    private static partial Regex Injection();
    [GeneratedRegex(@"(?i)(\bsk-[a-z0-9_-]{12,}\b|\bbearer\s+[a-z0-9._-]{12,}\b|-----BEGIN [A-Z ]*PRIVATE KEY-----|\b[A-Z0-9._%+-]+@[A-Z0-9.-]+\.[A-Z]{2,}\b)", RegexOptions.CultureInvariant, 50)]
    private static partial Regex Sensitive();

    public static Result<Unit> Screen(string json)
    {
        if (!JsonPayload.IsValid(json)) return RuntimeErrors.Fail<Unit>("agent_content_invalid");
        using var doc = JsonDocument.Parse(json);
        try
        {
            return Safe(doc.RootElement) ? Result<Unit>.Success(default) :
                RuntimeErrors.Fail<Unit>("agent_content_policy_denied", ErrorKind.Forbidden);
        }
        catch (RegexMatchTimeoutException)
        {
            return RuntimeErrors.Fail<Unit>("agent_content_policy_timeout", ErrorKind.Forbidden);
        }
    }

    private static bool Safe(JsonElement item) => item.ValueKind switch
    {
        JsonValueKind.Object => item.EnumerateObject().All(p => SafeText(p.Name) && Safe(p.Value)),
        JsonValueKind.Array => item.EnumerateArray().All(Safe),
        JsonValueKind.String => SafeText(item.GetString()!),
        _ => true
    };
    private static bool SafeText(string text) => !Injection().IsMatch(text) && !Sensitive().IsMatch(text);

    public static Result<Unit> ValidateOutput(AgentProfile? profile, string json)
    {
        if (profile is null) return Result<Unit>.Success(default);
        var screened = Screen(json);
        if (!screened.IsSuccess || !profile.RequireCitation) return screened;
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.ValueKind == JsonValueKind.Object &&
            doc.RootElement.TryGetProperty("citation", out var citation) && citation.ValueKind == JsonValueKind.String &&
            profile.Knowledge.Any(d => citation.GetString() == $"{d.Id}@{d.Version}")
            ? Result<Unit>.Success(default) : RuntimeErrors.Fail<Unit>("agent_citation_denied", ErrorKind.Validation);
    }
}
