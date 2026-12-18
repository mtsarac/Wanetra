using System.Text.Json;
using System.Text.Json.Nodes;
using Wanetra.Domain;

namespace Wanetra.Application.Notifications;

public sealed class NotificationConfigurationService(
    INotificationConfigurationRepository repository,
    IEnumerable<INotificationProvider> providers,
    NotificationSecretProtector secretProtector,
    TimeProvider timeProvider)
{
    public Task<IReadOnlyList<NotificationConfiguration>> ListAsync(CancellationToken cancellationToken) =>
        repository.ListAsync(cancellationToken);

    public async Task<IReadOnlyList<NotificationConfiguration>> SaveAsync(
        IReadOnlyList<(string Provider, bool Enabled, string ConfigurationJson)> configurations,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var stored = (await repository.ListAsync(cancellationToken))
            .ToDictionary(configuration => configuration.Provider, StringComparer.OrdinalIgnoreCase);
        var prepared = new List<NotificationConfiguration>();
        foreach (var configuration in configurations)
        {
            stored.TryGetValue(configuration.Provider, out var existing);
            if (existing is null
                && !configuration.Enabled
                && IsUnconfigured(configuration.Provider, configuration.ConfigurationJson))
            {
                continue;
            }
            string json;
            IReadOnlyList<string> retainedSecretPaths;
            if (string.IsNullOrWhiteSpace(configuration.ConfigurationJson))
            {
                if (existing is null)
                {
                    continue;
                }

                json = existing.ConfigurationJson;
                retainedSecretPaths = RetainedSecretPaths(configuration.Provider, existing, null);
            }
            else
            {
                json = existing is null
                    ? configuration.ConfigurationJson
                    : MergeBlankFields(existing.ConfigurationJson, configuration.ConfigurationJson);
                retainedSecretPaths = existing is null
                    ? []
                    : RetainedSecretPaths(configuration.Provider, existing, configuration.ConfigurationJson);
            }

            NotificationConfigurationJson.EnsureUnambiguous(json);
            Validate(configuration.Provider, json);
            prepared.Add(new NotificationConfiguration
            {
                Id = existing?.Id ?? 0,
                Provider = configuration.Provider,
                Enabled = configuration.Enabled,
                ConfigurationJson = json,
                RetainedSecretPaths = retainedSecretPaths,
                CreatedAt = existing?.CreatedAt ?? now,
                UpdatedAt = now,
            });
        }

        await repository.SaveAsync(prepared, cancellationToken);
        return await repository.ListAsync(cancellationToken);
    }

    public void Validate(string provider, string configurationJson)
    {
        var notificationProvider = FindProvider(provider)
            ?? throw new ArgumentException($"Unknown provider: {provider}", nameof(provider));
        notificationProvider.ValidateConfiguration(configurationJson);
    }

    private INotificationProvider? FindProvider(string provider) =>
        providers.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, provider, StringComparison.OrdinalIgnoreCase));

    private bool IsUnconfigured(string provider, string configurationJson)
    {
        if (string.IsNullOrWhiteSpace(configurationJson))
        {
            return true;
        }

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(configurationJson);
        }
        catch (JsonException)
        {
            return false;
        }

        if (node is not JsonObject configuration)
        {
            return false;
        }

        return FindProvider(provider)?.IsUnconfigured(configuration) ?? false;
    }

    private IReadOnlyList<string> RetainedSecretPaths(
        string provider,
        NotificationConfiguration existing,
        string? updateConfigurationJson) =>
        secretProtector.RetainedSecretPaths(provider, existing.ConfigurationJson, updateConfigurationJson);

    private static string MergeBlankFields(string storedJson, string updateJson)
    {
        JsonNode? storedNode;
        JsonNode? updateNode;
        try
        {
            storedNode = JsonNode.Parse(storedJson);
            updateNode = JsonNode.Parse(updateJson);
        }
        catch (JsonException)
        {
            throw new ArgumentException("Invalid notification configuration JSON.");
        }

        if (storedNode is not JsonObject stored || updateNode is not JsonObject update)
        {
            return updateJson;
        }

        var merged = new JsonObject();
        foreach (var (key, storedValue) in stored)
        {
            merged[key] = update.TryGetPropertyValue(key, out var updatedValue)
                && !NotificationJson.IsBlank(updatedValue)
                ? updatedValue?.DeepClone()
                : storedValue?.DeepClone();
        }

        foreach (var (key, updatedValue) in update)
        {
            if (!stored.TryGetPropertyValue(key, out _))
            {
                merged[key] = updatedValue?.DeepClone();
            }
        }

        return merged.ToJsonString();
    }
}
