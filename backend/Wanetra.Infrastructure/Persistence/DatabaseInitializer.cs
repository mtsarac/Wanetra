using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Wanetra.Infrastructure.Persistence;

public static class DatabaseInitializer
{
    public static async Task InitializeDatabaseAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(DatabaseInitializer));
        var dataSource = dbContext.Database.GetDbConnection().DataSource;

        try
        {
            var directory = Path.GetDirectoryName(dataSource);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var pending = (await dbContext.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
            if (pending.Count > 0 && (await dbContext.Database.GetAppliedMigrationsAsync(cancellationToken)).Any())
            {
                await dbContext.Database.OpenConnectionAsync(cancellationToken);
                try
                {
                    var backupPath = await DatabaseBackup.CreateAsync(
                        dbContext.Database.GetDbConnection(),
                        Path.Combine(directory ?? ".", DatabaseBackup.DirectoryName),
                        DateTime.UtcNow,
                        cancellationToken);
                    logger.LogInformation(
                        "Database backup written to {BackupPath} before applying {MigrationCount} migrations",
                        backupPath,
                        pending.Count);
                }
                finally
                {
                    await dbContext.Database.CloseConnectionAsync();
                }
            }

            if (pending.Count > 0)
            {
                await LogInvalidDeliveriesAsync(dbContext, logger, cancellationToken);
            }
            await dbContext.Database.MigrateAsync(cancellationToken);

            logger.LogInformation("Database migration completed at {DatabasePath} ({MigrationCount} applied)", dataSource, pending.Count);
        }
        catch (Exception ex)
        {
            logger.LogCritical(ex, "Database initialization failed at {DatabasePath}", dataSource);
            throw;
        }
    }

    private static readonly string[] DeliveryTargetColumns = ["DegradationEventId", "OutageId", "DeviceAlertId"];

    private static async Task LogInvalidDeliveriesAsync(
        WanetraDbContext dbContext, ILogger logger, CancellationToken cancellationToken)
    {
        await dbContext.Database.OpenConnectionAsync(cancellationToken);
        var connection = dbContext.Database.GetDbConnection();

        try
        {
            var columns = new List<string>();
            await using (var command = connection.CreateCommand())
            {
                command.CommandText = "PRAGMA table_info(\"NotificationDeliveries\");";
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    columns.Add(reader.GetString(1));
                }
            }

            var targets = DeliveryTargetColumns
                .Where(target => columns.Contains(target, StringComparer.OrdinalIgnoreCase))
                .ToList();
            if (targets.Count == 0)
            {
                return;
            }

            var exactlyOneTarget = string.Join(" + ", targets.Select(target => $"(\"{target}\" IS NOT NULL)"));
            var ids = new List<long>();
            await using (var command = connection.CreateCommand())
            {
                command.CommandText =
                    $"SELECT \"Id\" FROM \"NotificationDeliveries\" WHERE {exactlyOneTarget} <> 1 ORDER BY \"Id\";";
                await using var reader = await command.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    ids.Add(reader.GetInt64(0));
                }
            }

            if (ids.Count > 0)
            {
                logger.LogWarning(
                    "Removing {DeliveryCount} notification deliveries that do not name exactly one target: {DeliveryIds}",
                    ids.Count,
                    string.Join(", ", ids));
            }
        }
        finally
        {
            await dbContext.Database.CloseConnectionAsync();
        }
    }
}
