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
            var protectedJson = secretProtector.Protect(configuration.Provider, configuration.ConfigurationJson);
            if (protectedJson == configuration.ConfigurationJson)
            {
                continue;
            }

            configuration.ConfigurationJson = protectedJson;
            changed = true;
        }

        if (changed)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }
}
