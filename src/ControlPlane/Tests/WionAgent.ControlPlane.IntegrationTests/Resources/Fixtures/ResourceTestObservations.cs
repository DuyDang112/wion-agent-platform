using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using System.Collections.Concurrent;
using System.Data.Common;
using WionAgent.ControlPlane.Tests.Infrastructure;
using Xunit;

namespace WionAgent.ControlPlane.Tests.Resources.Fixtures;

internal sealed class ResourceTestObservations : DbCommandInterceptor, ILoggerProvider
{
    internal ConcurrentQueue<string> ReadCommands { get; } = new();

    internal ConcurrentQueue<string> Logs { get; } = new();

    internal async Task<T> MeasureAsync<T>(
        Func<Task<T>> read,
        int expectedQueries = 1)
    {
        ReadCommands.Clear();
        var result = await read();
        Assert.Equal(expectedQueries, ReadCommands.Count);
        return result;
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        if (command.CommandText.TrimStart().StartsWith("SELECT ", StringComparison.OrdinalIgnoreCase))
        {
            ReadCommands.Enqueue(command.CommandText);
        }

        return ValueTask.FromResult(result);
    }

    public ILogger CreateLogger(string categoryName) => new CaptureLogger(Logs);

    public void Dispose()
    {
    }

    private sealed class CaptureLogger(ConcurrentQueue<string> entries) : ILogger
    {
        public bool IsEnabled(LogLevel logLevel) => true;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            entries.Enqueue(formatter(state, exception) + (exception is null ? "" : $"\n{exception}"));
    }
}
