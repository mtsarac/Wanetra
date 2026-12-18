using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Wanetra.Application.Notifications;
using Wanetra.Domain;

namespace Wanetra.Infrastructure.Persistence;

internal sealed class NotificationConfigurationRepository(
    WanetraDbContext dbContext,
    NotificationSecretProtector secretProtector,
    ILogger<NotificationConfigurationRepository> logger) : INotificationConfigurationRepository
{
    public async Task<IReadOnlyList<NotificationConfiguration>> ListAsync(CancellationToken cancellationToken)
    {
        var stored = await dbContext.NotificationConfigurations
            .AsNoTracking()
            .OrderBy(configuration => configuration.Id)
            .ToListAsync(cancellationToken);
        foreach (var configuration in stored)
        {
            configuration.SecretsUnreadable = false;
        }

        foreach (var configuration in stored.Where(configuration => configuration.SecretsEncrypted))
        {
            configuration.ConfigurationJson = Unprotect(configuration);
        }

        return stored;
    }

    private string Unprotect(NotificationConfiguration configuration)
    {
        try
        {
            return secretProtector.Unprotect(configuration.Provider, configuration.ConfigurationJson);
        }
        catch (InvalidOperationException exception)
        {
            logger.LogError(
                exception,
                "Notification secrets for {Provider} could not be decrypted. The Data Protection key ring may be missing or was replaced.",
                configuration.Provider);
            configuration.SecretsUnreadable = true;
            return configuration.ConfigurationJson;
        }
    }

    public async Task SaveAsync(IReadOnlyList<NotificationConfiguration> configurations, CancellationToken cancellationToken)
    {
        var stored = await dbContext.NotificationConfigurations.ToListAsync(cancellationToken);
        var byId = stored.ToDictionary(configuration => configuration.Id);
        var retainedIds = configurations.Where(configuration => configuration.Id != 0)
            .Select(configuration => configuration.Id)
            .ToHashSet();

        var created = new List<(NotificationConfiguration Input, NotificationConfiguration Entity)>();
        dbContext.NotificationConfigurations.RemoveRange(stored.Where(configuration => !retainedIds.Contains(configuration.Id)));
        foreach (var configuration in configurations)
        {
            var storedJson = configuration.Id == 0 ? null : byId[configuration.Id].ConfigurationJson;
            var protectedJson = secretProtector.Protect(
                configuration.Provider,
                configuration.ConfigurationJson,
                storedJson,
                configuration.RetainedSecretPaths);
            if (configuration.Id == 0)
            {
                var entity = new NotificationConfiguration
                {
                    Provider = configuration.Provider,
                    Enabled = configuration.Enabled,
                    ConfigurationJson = protectedJson,
                    SecretsEncrypted = true,
                    CreatedAt = configuration.CreatedAt,
                    UpdatedAt = configuration.UpdatedAt,
                };
                dbContext.NotificationConfigurations.Add(entity);
                created.Add((configuration, entity));
                continue;
            }

            var existing = byId[configuration.Id];
            existing.Provider = configuration.Provider;
            existing.Enabled = configuration.Enabled;
            existing.ConfigurationJson = protectedJson;
            existing.SecretsEncrypted = true;
            existing.UpdatedAt = configuration.UpdatedAt;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        foreach (var (input, entity) in created)
        {
            input.Id = entity.Id;
        }
    }
}
