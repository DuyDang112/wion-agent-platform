using System.Diagnostics;

namespace WionAgent.ControlPlane.Tests.Infrastructure;

internal sealed class ControlHostProcess : IAsyncDisposable
{
    private const string Listening = "Now listening on: ";
    private readonly TaskCompletionSource<Uri> address = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Process process;

    internal ControlHostProcess(ProcessStartInfo start)
    {
        process = new Process { StartInfo = start, EnableRaisingEvents = true };
        process.OutputDataReceived += (_, e) => CaptureAddress(e.Data);
        process.ErrorDataReceived += (_, _) => { };
        process.Exited += (_, _) =>
            address.TrySetException(new InvalidOperationException($"Control Plane host exited with {process.ExitCode}."));

        try
        {
            if (!process.Start())
            {
                throw new InvalidOperationException("Control Plane host did not start.");
            }

            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        catch
        {
            process.Dispose();
            throw;
        }
    }

    internal Task<Uri> WaitForAddressAsync(CancellationToken ct) => address.Task.WaitAsync(ct);

    internal async Task WaitForExitAsync(CancellationToken ct)
    {
        await process.WaitForExitAsync(ct);
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"Platform provisioning exited with {process.ExitCode}.");
        }
    }

    public async ValueTask DisposeAsync()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }

            await process.WaitForExitAsync(deadline.Token);
        }
        finally
        {
            process.Dispose();
        }
    }

    private void CaptureAddress(string? line)
    {
        var index = line?.IndexOf(Listening, StringComparison.Ordinal) ?? -1;
        if (index >= 0 && Uri.TryCreate(line![(index + Listening.Length)..], UriKind.Absolute, out var uri))
        {
            address.TrySetResult(uri);
        }
    }
}
