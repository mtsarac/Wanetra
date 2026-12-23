using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wanetra.Application.Notifications;

namespace Wanetra.Infrastructure.Persistence;

public static class NotificationSecretMigration
{
    public static async Task MigrateNotificationSecretsAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<WanetraDbContext>();
        var configurations = await dbContext.NotificationConfigurations.ToListAsync(cancellationToken);
        if (configurations.Count == 0)
        {
            return;
        }

        var secretProtector = scope.ServiceProvider.GetRequiredService<NotificationSecretProtector>();
        var changed = false;
        foreach (var configuration in configurations)
        {
            if (configuration.SecretsEncrypted)
            {
                continue;
            }

            var json = NotificationConfigurationJson.DeduplicateExact(configuration.ConfigurationJson);
            var protectedJson = secretProtector.Protect(configuration.Provider, json);
            if (protectedJson == json)
            {
                continue;
            }

            configuration.ConfigurationJson = protectedJson;
            configuration.SecretsEncrypted = true;
            changed = true;
        }

        if (!changed)
        {
            return;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE);", cancellationToken);
        await dbContext.Database.ExecuteSqlRawAsync("VACUUM;", cancellationToken);
    }
}
