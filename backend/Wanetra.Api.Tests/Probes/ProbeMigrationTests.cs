using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Wanetra.Domain;
using Wanetra.Infrastructure.Persistence;

namespace Wanetra.Api.Tests.Probes;

public class ProbeMigrationTests
{
    [Fact]
    public async Task Upgrading_keeps_existing_deliveries_attached_to_their_degradation_events()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WanetraDbContext>().UseSqlite(connection).Options;
        await using var db = new WanetraDbContext(options);
        await db.Database.MigrateAsync("20261018233014_AddAuth");

        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO "DegradationEvents"
                ("StartedAt", "Status", "Reason", "NotificationSent", "RecoveryNotificationSent",
                 "OpenedDeliveryInitialized", "RecoveryDeliveryInitialized",
                 "ConsecutiveHealthyMeasurements", "ConsecutiveUnhealthyMeasurements")
            VALUES ('2026-10-01T10:00:00Z', 'Recovered', 'old incident', 1, 1, 1, 1, 0, 0);

            INSERT INTO "NotificationDeliveries"
                ("DegradationEventId", "Trigger", "ConfigurationId", "Provider", "Status", "AttemptCount")
            VALUES (1, 'Opened', 7, 'webhook', 'Delivered', 1), (1, 'Recovered', 7, 'webhook', 'Delivered', 1);
            """);

        await db.Database.MigrateAsync();

        var degradation = await db.DegradationEvents.Include(e => e.NotificationDeliveries).SingleAsync();
        Assert.Equal(2, degradation.NotificationDeliveries.Count);
        Assert.All(degradation.NotificationDeliveries, delivery =>
        {
            Assert.Equal(degradation.Id, delivery.DegradationEventId);
            Assert.Null(delivery.OutageId);
            Assert.Equal(NotificationDeliveryStatus.Delivered, delivery.Status);
        });

        db.Outages.Add(new Outage
        {
            StartedAt = DateTime.UtcNow,
            Reason = "x",
            LastObservedAt = DateTime.UtcNow,
            NotificationDeliveries =
            [
                new NotificationDelivery { Trigger = NotificationTrigger.Opened, ConfigurationId = 7, Provider = "webhook" },
            ],
        });
        await db.SaveChangesAsync();
        Assert.Equal(1, await db.NotificationDeliveries.CountAsync(delivery => delivery.OutageId != null));
    }

    [Fact]
    public async Task Upgrading_keeps_existing_deliveries_attached_to_their_outages()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WanetraDbContext>().UseSqlite(connection).Options;
        await using var db = new WanetraDbContext(options);
        await db.Database.MigrateAsync("20261018233956_AddProbesAndOutages");

        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO "Outages"
                ("StartedAt", "Status", "Scope", "Reason", "LastObservedAt",
                 "NotificationSent", "RecoveryNotificationSent", "OpenedDeliveryInitialized", "RecoveryDeliveryInitialized")
            VALUES ('2026-10-01T10:00:00Z', 'Active', 'Wan', 'old outage', '2026-10-01T10:05:00Z', 0, 0, 1, 0);

            INSERT INTO "NotificationDeliveries"
                ("OutageId", "Trigger", "ConfigurationId", "Provider", "Status", "AttemptCount")
            VALUES (1, 'Opened', 7, 'webhook', 'Pending', 0);
            """);

        await db.Database.MigrateAsync();

        var outage = await db.Outages.Include(o => o.NotificationDeliveries).SingleAsync();
        var delivery = Assert.Single(outage.NotificationDeliveries);
        Assert.Null(delivery.DegradationEventId);
        Assert.Null(delivery.DeviceAlertId);
    }

    [Fact]
    public async Task Deliveries_must_name_exactly_one_target()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WanetraDbContext>().UseSqlite(connection).Options;

        long degradationEventId;
        long outageId;
        await using (var seed = new WanetraDbContext(options))
        {
            await seed.Database.MigrateAsync();
            var degradationEvent = new DegradationEvent { StartedAt = DateTime.UtcNow, Reason = "incident" };
            var outage = new Outage { StartedAt = DateTime.UtcNow, Reason = "outage", LastObservedAt = DateTime.UtcNow };
            seed.DegradationEvents.Add(degradationEvent);
            seed.Outages.Add(outage);
            await seed.SaveChangesAsync();
            degradationEventId = degradationEvent.Id;
            outageId = outage.Id;
        }

        await using (var valid = new WanetraDbContext(options))
        {
            valid.NotificationDeliveries.Add(new NotificationDelivery
            {
                DegradationEventId = degradationEventId,
                Trigger = NotificationTrigger.Opened,
                ConfigurationId = 1,
                Provider = "webhook",
            });
            await valid.SaveChangesAsync();
        }

        await using (var missing = new WanetraDbContext(options))
        {
            missing.NotificationDeliveries.Add(new NotificationDelivery
            {
                Trigger = NotificationTrigger.Opened,
                ConfigurationId = 2,
                Provider = "webhook",
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => missing.SaveChangesAsync());
        }

        await using (var doubled = new WanetraDbContext(options))
        {
            doubled.NotificationDeliveries.Add(new NotificationDelivery
            {
                DegradationEventId = degradationEventId,
                OutageId = outageId,
                Trigger = NotificationTrigger.Opened,
                ConfigurationId = 3,
                Provider = "webhook",
            });
            await Assert.ThrowsAsync<DbUpdateException>(() => doubled.SaveChangesAsync());
        }
    }

    [Fact]
    public async Task Upgrading_keeps_the_autoincrement_high_water_mark()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WanetraDbContext>().UseSqlite(connection).Options;
        await using var db = new WanetraDbContext(options);
        await db.Database.MigrateAsync("20261019000705_AddLanDiscovery");

        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO "DegradationEvents"
                ("StartedAt", "Status", "Reason", "NotificationSent", "RecoveryNotificationSent",
                 "ConsecutiveHealthyMeasurements", "ConsecutiveUnhealthyMeasurements")
            VALUES ('2026-10-01T10:00:00Z', 'Active', 'incident', 0, 0, 0, 1);

            INSERT INTO "NotificationDeliveries"
                ("DegradationEventId", "Trigger", "ConfigurationId", "Provider", "Status", "AttemptCount")
            VALUES (1, 'Opened', 1, 'webhook', 'Pending', 0),
                   (1, 'Opened', 2, 'webhook', 'Pending', 0),
                   (1, 'Opened', 3, 'webhook', 'Pending', 0);

            DELETE FROM "NotificationDeliveries" WHERE "Id" = 3;
            """);

        await db.Database.MigrateAsync();
        Assert.Equal(3, await SequenceAsync(db));

        await db.Database.MigrateAsync("20261019000705_AddLanDiscovery");
        Assert.Equal(3, await SequenceAsync(db));
    }

    private static Task<long> SequenceAsync(WanetraDbContext db) =>
        db.Database.SqlQueryRaw<long>(
            """SELECT "seq" AS "Value" FROM "sqlite_sequence" WHERE "name" = 'NotificationDeliveries'""").SingleAsync();

    [Fact]
    public async Task A_failed_upgrade_rolls_back_and_can_be_retried()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<WanetraDbContext>().UseSqlite(connection).Options;
        await using var db = new WanetraDbContext(options);
        await db.Database.MigrateAsync("20261019000705_AddLanDiscovery");
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO "DegradationEvents"
                ("StartedAt", "Status", "Reason", "NotificationSent", "RecoveryNotificationSent",
                 "ConsecutiveHealthyMeasurements", "ConsecutiveUnhealthyMeasurements")
            VALUES ('2026-10-01T10:00:00Z', 'Active', 'incident', 0, 0, 0, 1);

            INSERT INTO "NotificationDeliveries"
                ("DegradationEventId", "OutageId", "DeviceAlertId", "Trigger", "ConfigurationId", "Provider", "Status", "AttemptCount")
            VALUES (1, NULL, NULL, 'Opened', 1, 'webhook', 'Pending', 0),
                   (NULL, NULL, NULL, 'Opened', 2, 'webhook', 'Pending', 0),
                   (1, NULL, NULL, 'Opened', 3, 'webhook', 'Pending', 0);

            DROP INDEX "IX_NotificationDeliveries_DegradationEventId_Trigger_ConfigurationId";

            INSERT INTO "NotificationDeliveries"
                ("DegradationEventId", "OutageId", "DeviceAlertId", "Trigger", "ConfigurationId", "Provider", "Status", "AttemptCount")
            VALUES (1, NULL, NULL, 'Opened', 3, 'webhook', 'Pending', 0);
            """);

        var deliveryIds = await DeliveryIdsAsync(db);
        var sequence = await SequenceAsync(db);
        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();

        var failure = await Record.ExceptionAsync(() => db.Database.MigrateAsync());

        Assert.Contains("UNIQUE constraint failed", failure?.ToString());
        Assert.Equal(deliveryIds, await DeliveryIdsAsync(db));
        Assert.Equal(sequence, await SequenceAsync(db));
        Assert.Equal(applied, await db.Database.GetAppliedMigrationsAsync());
        Assert.Contains("20261218020209_AddDeliveryTargetCheck", await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(0, await db.Database.SqlQueryRaw<int>(
            """SELECT COUNT(*) AS "Value" FROM "sqlite_master" WHERE "name" = 'ef_temp_NotificationDeliveries'""").SingleAsync());
        Assert.DoesNotContain("CK_NotificationDeliveries_ExactlyOneTarget", await TableSqlAsync(db));

        await db.Database.ExecuteSqlRawAsync("""DELETE FROM "NotificationDeliveries" WHERE "Id" = 4;""");
        await db.Database.MigrateAsync();

        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.Equal(new long[] { 1, 3 }, await DeliveryIdsAsync(db));
        Assert.Equal(sequence, await SequenceAsync(db));
        Assert.Contains("CK_NotificationDeliveries_ExactlyOneTarget", await TableSqlAsync(db));
    }

    private static Task<List<long>> DeliveryIdsAsync(WanetraDbContext db) =>
        db.NotificationDeliveries.OrderBy(delivery => delivery.Id).Select(delivery => delivery.Id).ToListAsync();

    private static Task<string> TableSqlAsync(WanetraDbContext db) =>
        db.Database.SqlQueryRaw<string>(
            """SELECT "sql" AS "Value" FROM "sqlite_master" WHERE "name" = 'NotificationDeliveries' AND "type" = 'table'""").SingleAsync();
}
