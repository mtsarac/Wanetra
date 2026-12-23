using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wanetra.Api.Contracts;
using Wanetra.Domain;
using Wanetra.Infrastructure.Persistence;

namespace Wanetra.Api.Tests.Notifications;

public class NotificationSecretMigrationTests
{
    [Fact]
    public async Task Plaintext_notification_secrets_are_encrypted_on_startup()
    {
        await using var factory = new WanetraApiFactory();
        Directory.CreateDirectory(factory.DataPath);
        var dbPath = Path.Combine(factory.DataPath, "wanetra.db");
        var options = new DbContextOptionsBuilder<WanetraDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            .Options;
        await using (var db = new WanetraDbContext(options))
        {
            await db.Database.MigrateAsync();
            db.NotificationConfigurations.Add(new NotificationConfiguration
            {
                Provider = "ntfy",
                Enabled = true,
                ConfigurationJson =
                    """{"serverUrl":"https://ntfy.sh","topic":"wanetra","password":"legacy-password","token":"legacy-token"}""",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var client = factory.CreateApiClient();
        var response = await client.GetAsync("/api/notifications");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var list = await response.Content.ReadFromJsonAsync<NotificationConfigurationListResponse>();
        var ntfy = Assert.Single(list!.Configurations);
        Assert.Equal("https://ntfy.sh", ntfy.ServerUrl);
        Assert.True(ntfy.HasCredentials);

        using var scope = factory.Services.CreateScope();
        var stored = await scope.ServiceProvider.GetRequiredService<WanetraDbContext>()
            .NotificationConfigurations.AsNoTracking().SingleAsync();
        Assert.DoesNotContain("legacy-password", stored.ConfigurationJson);
        Assert.DoesNotContain("legacy-token", stored.ConfigurationJson);

        var configuration = (await scope.ServiceProvider
            .GetRequiredService<INotificationConfigurationRepository>()
            .ListAsync(CancellationToken.None)).Single();
        using var document = JsonDocument.Parse(configuration.ConfigurationJson);
        Assert.Equal("legacy-password", document.RootElement.GetProperty("password").GetString());
        Assert.Equal("legacy-token", document.RootElement.GetProperty("token").GetString());
    }

    [Fact]
    public async Task A_legacy_row_with_duplicate_json_properties_does_not_block_startup_and_is_encrypted()
    {
        await using var factory = new WanetraApiFactory();
        Directory.CreateDirectory(factory.DataPath);
        var dbPath = Path.Combine(factory.DataPath, "wanetra.db");
        var options = new DbContextOptionsBuilder<WanetraDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            .Options;
        await using (var db = new WanetraDbContext(options))
        {
            await db.Database.MigrateAsync();
            db.NotificationConfigurations.Add(new NotificationConfiguration
            {
                Provider = "ntfy",
                Enabled = true,
                ConfigurationJson =
                    """{"serverUrl":"https://ntfy.sh","topic":"wanetra","password":"first-secret","password":"second-secret"}""",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var client = factory.CreateApiClient();
        var response = await client.GetAsync("/api/notifications");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        using var scope = factory.Services.CreateScope();
        var stored = await scope.ServiceProvider.GetRequiredService<WanetraDbContext>()
            .NotificationConfigurations.AsNoTracking().SingleAsync();
        Assert.True(stored.SecretsEncrypted);
        Assert.DoesNotContain("second-secret", stored.ConfigurationJson);

        var configuration = Assert.Single(await scope.ServiceProvider
            .GetRequiredService<INotificationConfigurationRepository>()
            .ListAsync(CancellationToken.None));
        Assert.False(configuration.SecretsUnreadable);
        using var document = JsonDocument.Parse(configuration.ConfigurationJson);
        Assert.Equal("second-secret", document.RootElement.GetProperty("password").GetString());
    }

    [Fact]
    public async Task Migrated_plaintext_is_absent_from_the_database_and_wal_files()
    {
        await using var factory = new WanetraApiFactory();
        Directory.CreateDirectory(factory.DataPath);
        var dbPath = Path.Combine(factory.DataPath, "wanetra.db");
        var options = new DbContextOptionsBuilder<WanetraDbContext>()
            .UseSqlite($"Data Source={dbPath}")
            .Options;
        await using (var db = new WanetraDbContext(options))
        {
            await db.Database.MigrateAsync();
            db.NotificationConfigurations.Add(new NotificationConfiguration
            {
                Provider = "ntfy",
                Enabled = true,
                ConfigurationJson =
                    """{"serverUrl":"https://ntfy.sh","topic":"wanetra","password":"legacy-password","token":"legacy-token"}""",
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
            });
            await db.SaveChangesAsync();
        }

        var client = factory.CreateApiClient();
        var response = await client.GetAsync("/api/notifications");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var path = dbPath + suffix;
            if (!File.Exists(path))
            {
                continue;
            }

            var bytes = File.ReadAllBytes(path);
            Assert.True(bytes.AsSpan().IndexOf("legacy-password"u8) < 0, $"plaintext secret found in the {suffix} file");
            Assert.True(bytes.AsSpan().IndexOf("legacy-token"u8) < 0, $"plaintext secret found in the {suffix} file");
        }
    }
}
