using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace FamilyCoordinationApp.Tests.Integration;

/// <summary>
/// Holds the next INSERT into one table until released, so a test can act while a write is in flight: its
/// transaction open, its locks held, its rows not yet committed. Arm it, wait for <see cref="Reached"/>, then
/// <see cref="Release"/>.
/// </summary>
public sealed class HoldInsert(string table) : DbCommandInterceptor
{
    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _armed;

    public Task Reached => _reached.Task;

    public void Arm() => Interlocked.Exchange(ref _armed, 1);

    public void Release() => _released.TrySetResult();

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        await HoldAsync(command);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        await HoldAsync(command);
        return result;
    }

    private async Task HoldAsync(DbCommand command)
    {
        if (!command.CommandText.Contains($"INSERT INTO \"{table}\"", StringComparison.Ordinal)) return;
        if (Interlocked.Exchange(ref _armed, 0) == 0) return;
        _reached.TrySetResult();
        await _released.Task.WaitAsync(TimeSpan.FromSeconds(60));
    }
}
