using System.Collections.Concurrent;
using System.Diagnostics;

namespace WionAgent.Execution.E2E.Tests.Infrastructure;

/// <summary>Real host process; tests can SIGKILL an entire worker and start a fresh instance.</summary>
internal sealed class WorkerProcess : IAsyncDisposable
{
    private readonly Process _process;
    private readonly ConcurrentQueue<string> _tail = new();

    internal WorkerProcess(string root, string worker, string configuration,
        IReadOnlyDictionary<string, string> environment, string? fault)
        : this(root, Path.Combine(root, "src", "ExecutionPlane", "Workers", worker + ".Worker", "bin", configuration,
            "net10.0", $"WionAgent.{worker}.Worker.dll"), environment, fault) { }

    internal WorkerProcess(string root, string dll, IReadOnlyDictionary<string, string> environment, string? fault = null)
    {
        if (!File.Exists(dll)) throw new FileNotFoundException("Build worker hosts first.", dll);
        var info = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = root, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true
        };
        info.ArgumentList.Add(dll);
        // Do not forward developer credentials or other worker tokens.
        foreach (var key in info.Environment.Keys.Where(k => k.StartsWith("WION_", StringComparison.Ordinal) ||
                     k == "OPENAI_API_KEY" || k.StartsWith("TEMPORAL_", StringComparison.Ordinal)).ToArray())
            info.Environment.Remove(key);
        foreach (var (key, value) in environment) info.Environment[key] = value;
        if (fault is not null) info.Environment["WION_MOCK_FAULT"] = fault;
        _process = new Process { StartInfo = info, EnableRaisingEvents = true };
        _process.OutputDataReceived += (_, e) => Capture(e.Data);
        _process.ErrorDataReceived += (_, e) => Capture(e.Data);
        if (!_process.Start()) throw new InvalidOperationException("Worker did not start.");
        _process.BeginOutputReadLine();
        _process.BeginErrorReadLine();
    }

    private void Capture(string? line)
    {
        if (line is null) return;
        _tail.Enqueue(line);
        while (_tail.Count > 30) _tail.TryDequeue(out _);
    }

    internal string Diagnostics => $"pid={_process.Id}; exited={_process.HasExited}\n{string.Join('\n', _tail)}";

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited) _process.Kill(entireProcessTree: true);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try { await _process.WaitForExitAsync(timeout.Token); }
        finally { _process.Dispose(); }
    }
}
