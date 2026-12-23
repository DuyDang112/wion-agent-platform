using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;

namespace WionAgent.Execution.Tests.Infrastructure;

/// <summary>
/// Runs a real host process for abrupt replacement or graceful shutdown tests.
/// </summary>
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

    internal async Task ShutdownAsync()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var command = new ProcessStartInfo("kill") { UseShellExecute = false };
        command.ArgumentList.Add("-TERM");
        command.ArgumentList.Add(_process.Id.ToString(CultureInfo.InvariantCulture));

        using var signal = Process.Start(command)
            ?? throw new InvalidOperationException("Could not send SIGTERM.");
        await signal.WaitForExitAsync(timeout.Token);
        if (signal.ExitCode != 0)
        {
            throw new InvalidOperationException($"SIGTERM failed. {Diagnostics}");
        }

        await _process.WaitForExitAsync(timeout.Token);
        if (_process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Worker exited with {_process.ExitCode}. {Diagnostics}");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited) _process.Kill(entireProcessTree: true);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try { await _process.WaitForExitAsync(timeout.Token); }
        finally { _process.Dispose(); }
    }
}
