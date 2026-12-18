using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Wanetra.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDeliveryTargetCheck : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DELETE FROM "NotificationDeliveries"
                WHERE ("DegradationEventId" IS NOT NULL) + ("OutageId" IS NOT NULL) + ("DeviceAlertId" IS NOT NULL) <> 1;

                INSERT INTO "sqlite_sequence" ("name", "seq")
                SELECT 'ef_temp_NotificationDeliveries', "seq" FROM "sqlite_sequence"
                WHERE "name" = 'NotificationDeliveries'
                  AND NOT EXISTS (SELECT 1 FROM "sqlite_sequence" WHERE "name" = 'ef_temp_NotificationDeliveries');

                UPDATE "sqlite_sequence"
                SET "seq" = (SELECT "seq" FROM "sqlite_sequence" WHERE "name" = 'NotificationDeliveries')
                WHERE "name" = 'ef_temp_NotificationDeliveries'
                  AND "seq" < (SELECT "seq" FROM "sqlite_sequence" WHERE "name" = 'NotificationDeliveries');

                CREATE TABLE "ef_temp_NotificationDeliveries" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_NotificationDeliveries" PRIMARY KEY AUTOINCREMENT,
                    "AttemptCount" INTEGER NOT NULL,
                    "ConfigurationId" INTEGER NOT NULL,
                    "DegradationEventId" INTEGER NULL,
                    "DeliveredAt" TEXT NULL,
                    "DeviceAlertId" INTEGER NULL,
                    "LastAttemptAt" TEXT NULL,
                    "LastErrorSummary" TEXT NULL,
                    "OutageId" INTEGER NULL,
                    "Provider" TEXT NOT NULL,
                    "Status" TEXT NOT NULL,
                    "Trigger" TEXT NOT NULL,
                    CONSTRAINT "CK_NotificationDeliveries_ExactlyOneTarget" CHECK (("DegradationEventId" IS NOT NULL) + ("OutageId" IS NOT NULL) + ("DeviceAlertId" IS NOT NULL) = 1),
                    CONSTRAINT "FK_NotificationDeliveries_DegradationEvents_DegradationEventId" FOREIGN KEY ("DegradationEventId") REFERENCES "DegradationEvents" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_NotificationDeliveries_DeviceAlerts_DeviceAlertId" FOREIGN KEY ("DeviceAlertId") REFERENCES "DeviceAlerts" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_NotificationDeliveries_Outages_OutageId" FOREIGN KEY ("OutageId") REFERENCES "Outages" ("Id") ON DELETE CASCADE
                );

                INSERT INTO "ef_temp_NotificationDeliveries" ("Id", "AttemptCount", "ConfigurationId", "DegradationEventId", "DeliveredAt", "DeviceAlertId", "LastAttemptAt", "LastErrorSummary", "OutageId", "Provider", "Status", "Trigger")
                SELECT "Id", "AttemptCount", "ConfigurationId", "DegradationEventId", "DeliveredAt", "DeviceAlertId", "LastAttemptAt", "LastErrorSummary", "OutageId", "Provider", "Status", "Trigger"
                FROM "NotificationDeliveries";

                DROP TABLE "NotificationDeliveries";

                ALTER TABLE "ef_temp_NotificationDeliveries" RENAME TO "NotificationDeliveries";

                CREATE UNIQUE INDEX "IX_NotificationDeliveries_DegradationEventId_Trigger_ConfigurationId" ON "NotificationDeliveries" ("DegradationEventId", "Trigger", "ConfigurationId");

                CREATE UNIQUE INDEX "IX_NotificationDeliveries_DeviceAlertId_Trigger_ConfigurationId" ON "NotificationDeliveries" ("DeviceAlertId", "Trigger", "ConfigurationId");

                CREATE UNIQUE INDEX "IX_NotificationDeliveries_OutageId_Trigger_ConfigurationId" ON "NotificationDeliveries" ("OutageId", "Trigger", "ConfigurationId");
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                INSERT INTO "sqlite_sequence" ("name", "seq")
                SELECT 'ef_temp_NotificationDeliveries', "seq" FROM "sqlite_sequence"
                WHERE "name" = 'NotificationDeliveries'
                  AND NOT EXISTS (SELECT 1 FROM "sqlite_sequence" WHERE "name" = 'ef_temp_NotificationDeliveries');

                UPDATE "sqlite_sequence"
                SET "seq" = (SELECT "seq" FROM "sqlite_sequence" WHERE "name" = 'NotificationDeliveries')
                WHERE "name" = 'ef_temp_NotificationDeliveries'
                  AND "seq" < (SELECT "seq" FROM "sqlite_sequence" WHERE "name" = 'NotificationDeliveries');

                CREATE TABLE "ef_temp_NotificationDeliveries" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_NotificationDeliveries" PRIMARY KEY AUTOINCREMENT,
                    "AttemptCount" INTEGER NOT NULL,
                    "ConfigurationId" INTEGER NOT NULL,
                    "DegradationEventId" INTEGER NULL,
                    "DeliveredAt" TEXT NULL,
                    "DeviceAlertId" INTEGER NULL,
                    "LastAttemptAt" TEXT NULL,
                    "LastErrorSummary" TEXT NULL,
                    "OutageId" INTEGER NULL,
                    "Provider" TEXT NOT NULL,
                    "Status" TEXT NOT NULL,
                    "Trigger" TEXT NOT NULL,
                    CONSTRAINT "FK_NotificationDeliveries_DegradationEvents_DegradationEventId" FOREIGN KEY ("DegradationEventId") REFERENCES "DegradationEvents" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_NotificationDeliveries_DeviceAlerts_DeviceAlertId" FOREIGN KEY ("DeviceAlertId") REFERENCES "DeviceAlerts" ("Id") ON DELETE CASCADE,
                    CONSTRAINT "FK_NotificationDeliveries_Outages_OutageId" FOREIGN KEY ("OutageId") REFERENCES "Outages" ("Id") ON DELETE CASCADE
                );

                INSERT INTO "ef_temp_NotificationDeliveries" ("Id", "AttemptCount", "ConfigurationId", "DegradationEventId", "DeliveredAt", "DeviceAlertId", "LastAttemptAt", "LastErrorSummary", "OutageId", "Provider", "Status", "Trigger")
                SELECT "Id", "AttemptCount", "ConfigurationId", "DegradationEventId", "DeliveredAt", "DeviceAlertId", "LastAttemptAt", "LastErrorSummary", "OutageId", "Provider", "Status", "Trigger"
                FROM "NotificationDeliveries";

                DROP TABLE "NotificationDeliveries";

                ALTER TABLE "ef_temp_NotificationDeliveries" RENAME TO "NotificationDeliveries";

                CREATE UNIQUE INDEX "IX_NotificationDeliveries_DegradationEventId_Trigger_ConfigurationId" ON "NotificationDeliveries" ("DegradationEventId", "Trigger", "ConfigurationId");

                CREATE UNIQUE INDEX "IX_NotificationDeliveries_DeviceAlertId_Trigger_ConfigurationId" ON "NotificationDeliveries" ("DeviceAlertId", "Trigger", "ConfigurationId");

                CREATE UNIQUE INDEX "IX_NotificationDeliveries_OutageId_Trigger_ConfigurationId" ON "NotificationDeliveries" ("OutageId", "Trigger", "ConfigurationId");
                """);
        }
    }
}
