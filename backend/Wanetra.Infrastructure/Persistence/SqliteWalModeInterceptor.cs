using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Wanetra.Infrastructure.Persistence;

internal sealed class SqliteWalModeInterceptor : DbConnectionInterceptor
{
    private const string EnableWal = "PRAGMA journal_mode=WAL;";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) =>
        Execute(connection);

    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default) =>
        await ExecuteAsync(connection, cancellationToken);

    private static void Execute(DbConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = EnableWal;
        command.ExecuteNonQuery();
    }

    private static async Task ExecuteAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = EnableWal;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
