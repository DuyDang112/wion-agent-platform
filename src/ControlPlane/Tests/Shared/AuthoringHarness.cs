using System.Net.Http.Headers;

namespace WionAgent.ControlPlane.Tests;

internal sealed class AuthoringHarness(
    string url,
    IReadOnlyDictionary<string, string> tokens,
    IAsyncDisposable? process = null) : IAsyncDisposable
{
    internal HttpClient Client { get; } = new() { BaseAddress = new Uri(url), Timeout = TimeSpan.FromSeconds(15) };

    internal void Authenticate(string role = "editor") => Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens[role]);

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        if (process is not null)
        {
            await process.DisposeAsync();
        }
    }
}
