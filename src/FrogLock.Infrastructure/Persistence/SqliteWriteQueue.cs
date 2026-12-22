using System.Runtime.CompilerServices;
using System.Runtime.Versioning;
using FrogLock.Core.Common;
using Microsoft.Data.Sqlite;

namespace FrogLock.Infrastructure.Persistence;

[SupportedOSPlatform("windows")]
internal sealed class SqliteWriteQueue : IWriteBatch, IDisposable
{
    private readonly SqliteConnection _connection;
    private bool _disposed;
    private readonly SemaphoreSlim _turn = new(1, 1);

    public SqliteWriteQueue(SqliteConnectionFactory database) => _connection = database.OpenWrite();

    public Task ExecuteAsync(Action<WriteTransaction> writes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(writes);
        RejectAsynchronous(writes);
        return ExecuteAsync(transaction =>
        {
            writes(transaction);
            return true;
        }, cancellationToken);
    }

    public async Task<T> ExecuteAsync<T>(Func<WriteTransaction, T> writes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(writes);
        RejectAsynchronous(writes);
        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);
        var batch = new Batch(_connection);
        try
        {
            using var transaction = _connection.BeginTransaction(deferred: false);
            batch.Transaction = transaction;
            var result = writes(batch);
            transaction.Commit();
            return result;
        }
        finally
        {
            batch.Transaction = null;
            _turn.Release();
        }
    }

    internal static SqliteCommand Command(WriteTransaction batch, string sql)
    {
        var open = batch as Batch ?? throw new ArgumentException("El lote no es de SqliteWriteQueue.", nameof(batch));
        var transaction = open.Transaction ?? throw new InvalidOperationException("El lote ya terminó: sus escrituras van dentro del bloque.");
        var command = open.Connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _turn.Wait(TimeSpan.FromSeconds(5));
        _connection.Dispose();
        _turn.Dispose();
    }

    private static void RejectAsynchronous(Delegate writes)
    {
        var returns = writes.Method.ReturnType;
        if (writes.Method.IsDefined(typeof(AsyncStateMachineAttribute), inherit: false)
            || returns.IsAssignableTo(typeof(Task)) || returns == typeof(ValueTask)
            || (returns.IsGenericType && returns.GetGenericTypeDefinition() == typeof(ValueTask<>)))
        {
            throw new ArgumentException("Un lote no espera: el bloque de escrituras es síncrono y sin E/S fuera de la base.", nameof(writes));
        }
    }

    private sealed class Batch(SqliteConnection connection) : WriteTransaction
    {
        public SqliteConnection Connection { get; } = connection;

        public SqliteTransaction? Transaction { get; set; }
    }
}
