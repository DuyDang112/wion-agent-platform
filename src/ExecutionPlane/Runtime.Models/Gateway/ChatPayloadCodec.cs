using System.Text.Json;
using WionAgent.BuildingBlocks.Domain;
using WionAgent.Runtime.Abstractions;

namespace WionAgent.Runtime.Models;

internal sealed record ChatPayload(string System, string User);

internal static class ChatPayloadCodec
{
    internal static string Encode(ChatPayload payload) => JsonSerializer.Serialize(payload);

    internal static Result<ChatPayload> Decode(string json)
    {
        if (!JsonPayload.IsValid(json))
        {
            return RuntimeErrors.Fail<ChatPayload>("model_payload_invalid");
        }

        try
        {
            var data = JsonSerializer.Deserialize<ChatPayload>(json);
            return data is not null && data.System is not null && data.User is not null
                && Encode(data) == json
                ? Result<ChatPayload>.Success(data)
                : RuntimeErrors.Fail<ChatPayload>("model_payload_invalid");
        }
        catch (JsonException)
        {
            return RuntimeErrors.Fail<ChatPayload>("model_payload_invalid");
        }
    }
}
