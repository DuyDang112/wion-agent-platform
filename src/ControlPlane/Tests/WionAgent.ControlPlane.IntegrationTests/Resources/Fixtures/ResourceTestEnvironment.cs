using WionAgent.ControlPlane.Tests.Infrastructure;

namespace WionAgent.ControlPlane.Tests.Resources.Fixtures;

internal sealed class ResourceTestEnvironment : IDisposable
{
    private readonly Dictionary<string, string?> previous = new(StringComparer.Ordinal);

    internal void Set(
        string key,
        string value)
    {
        previous.Add(key, Environment.GetEnvironmentVariable(key));
        Environment.SetEnvironmentVariable(key, value);
    }

    public void Dispose()
    {
        foreach (var (key, value) in previous)
        {
            Environment.SetEnvironmentVariable(key, value);
        }
    }
}
