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
}
