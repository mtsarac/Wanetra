using Microsoft.Data.Sqlite;
using Wanetra.Infrastructure.Persistence;

namespace Wanetra.Api.Tests;

public class DatabaseBackupTests
{
    private static readonly DateTime Timestamp = new(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Backup_contains_the_database_content()
    {
        var directory = CreateTempDirectory();
        try
        {
            await using var connection = await OpenDatabaseAsync(directory);

            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "CREATE TABLE marker (value TEXT NOT NULL); INSERT INTO marker VALUES ('kept');";
                await command.ExecuteNonQueryAsync();
            }

            var backupPath = await DatabaseBackup.CreateAsync(
                connection,
                Path.Combine(directory, "backups"),
                Timestamp,
                CancellationToken.None);

            await using var backup = new SqliteConnection($"Data Source={backupPath}");
            await backup.OpenAsync();
            await using var read = backup.CreateCommand();
            read.CommandText = "SELECT value FROM marker;";
            Assert.Equal("kept", await read.ExecuteScalarAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Backup_keeps_only_the_newest_files()
    {
        var directory = CreateTempDirectory();
        try
        {
            await using var connection = await OpenDatabaseAsync(directory);
            var backupDirectory = Path.Combine(directory, "backups");
            Directory.CreateDirectory(backupDirectory);
            for (var index = 0; index < DatabaseBackup.RetainedCount + 1; index++)
            {
                await File.WriteAllTextAsync(
                    Path.Combine(backupDirectory, $"wanetra-2026010100000{index}000.db"),
                    "old");
            }

            var created = await DatabaseBackup.CreateAsync(
                connection,
                backupDirectory,
                Timestamp,
                CancellationToken.None);

            var remaining = Directory.GetFiles(backupDirectory)
                .Select(Path.GetFileName)
                .OrderBy(name => name, StringComparer.Ordinal)
                .ToArray();
            Assert.Equal(DatabaseBackup.RetainedCount, remaining.Length);
            Assert.Contains(Path.GetFileName(created), remaining);
            Assert.DoesNotContain("wanetra-20260101000000000.db", remaining);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(directory, recursive: true);
        }
    }

    private static string CreateTempDirectory() =>
        Directory.CreateTempSubdirectory("wanetra-backup-tests-").FullName;

    private static async Task<SqliteConnection> OpenDatabaseAsync(string directory)
    {
        var connection = new SqliteConnection($"Data Source={Path.Combine(directory, "wanetra.db")}");
        await connection.OpenAsync();
        return connection;
    }
}
