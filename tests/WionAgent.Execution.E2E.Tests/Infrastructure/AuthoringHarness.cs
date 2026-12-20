using System.Net.Http.Headers;

namespace WionAgent.Execution.E2E.Tests.Infrastructure;

internal sealed class AuthoringHarness(WorkerProcess process, string url, Dictionary<string, string> tokens) : IAsyncDisposable
{
    internal HttpClient Client { get; } = new() { BaseAddress = new Uri(url), Timeout = TimeSpan.FromSeconds(15) };

    internal void Authenticate(string role = "editor") => Client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens[role]);

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await process.DisposeAsync();
    }
}
