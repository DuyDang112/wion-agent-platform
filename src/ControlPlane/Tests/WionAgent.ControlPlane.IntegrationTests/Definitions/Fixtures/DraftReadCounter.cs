using Microsoft.EntityFrameworkCore.Diagnostics;
using System.Data.Common;
using WionAgent.ControlPlane.Tests.Infrastructure;

namespace WionAgent.ControlPlane.Tests.Definitions.Fixtures;

internal sealed class DraftReadCounter : DbCommandInterceptor
{
    private int count;

    internal int Count => Volatile.Read(ref count);

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains("control.drafts", StringComparison.Ordinal))
        {
            Interlocked.Increment(ref count);
        }

        return ValueTask.FromResult(result);
    }
}
