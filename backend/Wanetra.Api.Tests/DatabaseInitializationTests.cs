using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Wanetra.Domain;
using Wanetra.Infrastructure;
using Wanetra.Infrastructure.Persistence;

namespace Wanetra.Api.Tests;

public class DatabaseInitializationTests(WanetraApiFactory factory) : IClassFixture<WanetraApiFactory>
{
    [Fact]
    public async Task Startup_creates_database_in_empty_data_directory()
    {
        using var scope = factory.Services.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();

        Assert.True(File.Exists(Path.Combine(factory.DataPath, DependencyInjection.DatabaseFileName)));
        Assert.Empty(await dbContext.Database.GetPendingMigrationsAsync());
        Assert.False(dbContext.Database.HasPendingModelChanges());
    }

    [Fact]
    public void Startup_does_not_back_up_a_fresh_install()
    {
        using var scope = factory.Services.CreateScope();

        Assert.False(Directory.Exists(Path.Combine(factory.DataPath, "backups")));
    }

    [Fact]
    public async Task Startup_backs_up_when_a_migration_is_pending_on_an_existing_database()
    {
        var dataPath = Directory.CreateTempSubdirectory("wanetra-migration-backup-tests-").FullName;
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddInfrastructure(dataPath);
            await using var provider = services.BuildServiceProvider();

            using (var scope = provider.CreateScope())
            {
                var dbContext = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
                var firstMigration = dbContext.Database.GetMigrations().First();
                await dbContext.Database.MigrateAsync(firstMigration);
            }

            await provider.InitializeDatabaseAsync();

            var backup = Assert.Single(Directory.GetFiles(Path.Combine(dataPath, "backups")));
            Assert.True(new FileInfo(backup).Length > 0);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public async Task Startup_does_not_back_up_when_no_migration_is_pending()
    {
        var dataPath = Directory.CreateTempSubdirectory("wanetra-no-pending-tests-").FullName;
        try
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddInfrastructure(dataPath);
            await using var provider = services.BuildServiceProvider();
            await provider.InitializeDatabaseAsync();

            var backupDirectory = Path.Combine(dataPath, "backups");
            Directory.CreateDirectory(backupDirectory);
            var sentinel = Path.Combine(backupDirectory, "wanetra-20260101000000000.db");
            await File.WriteAllTextAsync(sentinel, "old");

            await provider.InitializeDatabaseAsync();

            Assert.Equal(new[] { sentinel }, Directory.GetFiles(backupDirectory));
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(dataPath, recursive: true);
        }
    }

    [Fact]
    public async Task Timestamps_are_read_back_as_utc()
    {
        var timestamp = new DateTime(2026, 9, 17, 15, 0, 0, DateTimeKind.Utc);

        using (var scope = factory.Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
            dbContext.SpeedTestResults.Add(new SpeedTestResult { Engine = "librespeed", Timestamp = timestamp, Success = true });
            await dbContext.SaveChangesAsync();
        }

        using (var scope = factory.Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
            var stored = await dbContext.SpeedTestResults.SingleAsync(x => x.Timestamp == timestamp);

            Assert.Equal(DateTimeKind.Utc, stored.Timestamp.Kind);
            Assert.Equal(timestamp, stored.Timestamp);
        }
    }
}
