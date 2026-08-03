using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace NovelVerse.Api.Tests.Identity;

public sealed class SqlCommandCounter : DbCommandInterceptor
{
    private readonly object _captureLock = new();
    private int _readerCommands;
    private int _nonQueryCommands;
    private int _scalarCommands;
    public int ReaderCommands => Volatile.Read(ref _readerCommands);
    public int TotalCommands => ReaderCommands +
        Volatile.Read(ref _nonQueryCommands) + Volatile.Read(ref _scalarCommands);
    public string? LastReaderCommandText { get; private set; }
    public IReadOnlyList<(string Name, object? Value)> LastReaderParameters { get; private set; } = [];
    public void Reset()
    {
        Interlocked.Exchange(ref _readerCommands, 0);
        Interlocked.Exchange(ref _nonQueryCommands, 0);
        Interlocked.Exchange(ref _scalarCommands, 0);
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _readerCommands);
        lock (_captureLock)
        {
            LastReaderCommandText = command.CommandText;
            LastReaderParameters = command.Parameters.Cast<DbParameter>()
                .Select(parameter => (parameter.ParameterName,
                    parameter.Value is DBNull ? null : parameter.Value))
                .ToArray();
        }
        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _nonQueryCommands);
        return ValueTask.FromResult(result);
    }

    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<object> result,
        CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _scalarCommands);
        return ValueTask.FromResult(result);
    }
}
