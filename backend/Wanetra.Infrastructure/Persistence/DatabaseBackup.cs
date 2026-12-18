using System.Data.Common;
using System.Globalization;

namespace Wanetra.Infrastructure.Persistence;

internal static class DatabaseBackup
{
    internal const int RetainedCount = 5;
    internal const string DirectoryName = "backups";
    private const string FilePrefix = "wanetra-";
    private const string FileExtension = ".db";
    private const string TimestampFormat = "yyyyMMddHHmmssfff";

    internal static async Task<string> CreateAsync(
        DbConnection connection,
        string backupDirectory,
        DateTime timestampUtc,
        CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(backupDirectory);
        var timestamp = timestampUtc.ToString(TimestampFormat, CultureInfo.InvariantCulture);
        var backupPath = Path.Combine(backupDirectory, $"{FilePrefix}{timestamp}{FileExtension}");

        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "VACUUM INTO $backupPath;";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "$backupPath";
            parameter.Value = backupPath;
            command.Parameters.Add(parameter);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        Prune(backupDirectory);
        return backupPath;
    }

    private static void Prune(string backupDirectory)
    {
        var expired = Directory.EnumerateFiles(backupDirectory, $"{FilePrefix}*{FileExtension}")
            .OrderByDescending(path => Path.GetFileName(path), StringComparer.Ordinal)
            .Skip(RetainedCount)
            .ToList();

        foreach (var path in expired)
        {
            File.Delete(path);
        }
    }
}
