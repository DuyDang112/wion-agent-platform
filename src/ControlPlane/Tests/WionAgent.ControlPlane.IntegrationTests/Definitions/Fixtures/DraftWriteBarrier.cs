using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;
using System.Collections.Concurrent;
using System.Data.Common;
using WionAgent.ControlPlane.Tests.Infrastructure;
using WionAgent.Persistence.PostgreSql.Entities;

namespace WionAgent.ControlPlane.Tests.Definitions.Fixtures;

internal sealed class DraftWriteBarrier(string statement) : DbCommandInterceptor
{
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private readonly ConcurrentQueue<Writer> writers = new();

    internal Writer[] Writers => writers.ToArray();

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        if (!command.CommandText.Contains(statement, StringComparison.Ordinal))
        {
            return result;
        }

        var context = eventData.Context!;
        var draft = context.ChangeTracker.Entries<DraftsRow>().Single();
        writers.Enqueue(new Writer(
            context.ContextId.InstanceId,
            ((NpgsqlConnection)command.Connection!).ProcessID,
            draft.Property(row => row.Revision).OriginalValue,
            draft.Entity.Revision));
        if (writers.Count == 2)
        {
            ready.TrySetResult();
        }

        await ready.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
        return result;
    }

    internal sealed record Writer(
        Guid ContextId,
        int ProcessId,
        long OriginalRevision,
        long Revision);
}
