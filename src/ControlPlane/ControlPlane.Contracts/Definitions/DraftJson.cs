using System.Text.Json;
using System.Text.Json.Serialization;

namespace WionAgent.ControlPlane.Contracts.Definitions;

public static class DraftJson
{
    public static JsonSerializerOptions Options
    {
        get;
    } = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        MaxDepth = 32
    };
}
