namespace WionAgent.Runtime.Abstractions;

/// <summary>Model names and request limits shared by catalog validation and provider adapters.</summary>
public static class ModelAdapterDefaults
{
    public const string MockModelName = "refund-advice-v1";
    public const string OpenAiModelName = "gpt-5.4-mini-2026-03-17";
    public const int OpenAiOutputTokens = 512;
}
