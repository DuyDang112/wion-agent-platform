namespace WionAgent.ControlPlane.Resources.Domain;

public sealed record ModelProviderSettings(
    string DefaultProvider,
    bool AllowMock,
    bool AllowOpenAi,
    bool AllowAnthropic,
    bool AllowLocal)
{
    public bool Allows(string provider) => provider switch
    {
        "mock" => AllowMock,
        "openai" => AllowOpenAi,
        "anthropic" => AllowAnthropic,
        "local" => AllowLocal,
        _ => false
    };
}
