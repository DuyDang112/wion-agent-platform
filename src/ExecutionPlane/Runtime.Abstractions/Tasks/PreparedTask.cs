using System.Text.Json.Serialization;

namespace WionAgent.Runtime.Abstractions;

/// <summary>Task pin and verified input for one bound activity attempt.</summary>
public sealed class PreparedTask
{
    internal PreparedTask(ExecutionScope scope, PinnedTaskDefinition pin, string inputJson)
    {
        Request = new(scope, pin.VersionId, pin.PreparedInput);
        Pin = pin;
        InputJson = inputJson;
    }

    public TaskExecutionRequest Request
    {
        get;
    }

    public PinnedTaskDefinition Pin
    {
        get;
    }

    [JsonIgnore]
    public string InputJson
    {
        get;
    }
}
