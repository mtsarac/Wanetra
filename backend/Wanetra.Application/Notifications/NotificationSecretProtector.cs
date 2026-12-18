using System.Text.Json;
using System.Text.Json.Nodes;

namespace Wanetra.Application.Notifications;

public sealed class NotificationSecretProtector(ISecretProtector secretProtector)
{
    private const string NtfyProvider = "ntfy";
    private const string WebhookProvider = "webhook";
    private const string HeadersField = "headers";
    private const string PasswordField = "password";
    private const string TokenField = "token";

    private readonly record struct SecretTarget(JsonObject Owner, string Name, string Path);

    public string Protect(string provider, string configurationJson) =>
        Transform(provider, configurationJson, secretProtector.Protect);

    public string Protect(
        string provider,
        string configurationJson,
        string? storedConfigurationJson,
        IReadOnlyCollection<string> retainedSecretPaths)
    {
        if (string.IsNullOrWhiteSpace(configurationJson) || ParseObject(configurationJson) is not { } root)
        {
            return configurationJson;
        }

        if (retainedSecretPaths.Count == 0
            || string.IsNullOrWhiteSpace(storedConfigurationJson)
            || ParseObject(storedConfigurationJson) is not { } stored)
        {
            return Transform(provider, configurationJson, secretProtector.Protect);
        }

        var retained = new HashSet<string>(retainedSecretPaths, StringComparer.Ordinal);
        var storedTargets = StoredTargets(provider, stored);
        var changed = false;
        foreach (var target in SecretTargets(provider, root))
        {
            if (target.Owner[target.Name] is not JsonValue value
                || !value.TryGetValue<string>(out var text)
                || string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            if (retained.Contains(target.Path))
            {
                if (storedTargets.TryGetValue(target.Path, out var storedText) && storedText != text)
                {
                    target.Owner[target.Name] = storedText;
                    changed = true;
                }

                continue;
            }

            target.Owner[target.Name] = secretProtector.Protect(text);
            changed = true;
        }

        return changed ? root.ToJsonString() : configurationJson;
    }

    public string Unprotect(string provider, string configurationJson) =>
        Transform(provider, configurationJson, secretProtector.Unprotect);

    public IReadOnlyList<string> RetainedSecretPaths(
        string provider,
        string storedConfigurationJson,
        string? updateConfigurationJson)
    {
        if (string.IsNullOrWhiteSpace(storedConfigurationJson) || ParseObject(storedConfigurationJson) is not { } stored)
        {
            return [];
        }

        JsonObject? update = null;
        if (!string.IsNullOrWhiteSpace(updateConfigurationJson))
        {
            update = ParseObject(updateConfigurationJson);
        }

        var retained = new List<string>();
        foreach (var (key, value) in stored)
        {
            if (update is not null
                && update.TryGetPropertyValue(key, out var updated)
                && !NotificationJson.IsBlank(updated))
            {
                continue;
            }

            foreach (var target in TargetsFor(provider, stored, key, value))
            {
                if (target.Owner[target.Name] is JsonValue jsonValue
                    && jsonValue.TryGetValue<string>(out var text)
                    && !string.IsNullOrWhiteSpace(text))
                {
                    retained.Add(target.Path);
                }
            }
        }

        return retained;
    }

    private string Transform(string provider, string configurationJson, Func<string, string> transform)
    {
        if (string.IsNullOrWhiteSpace(configurationJson)
            || ParseObject(configurationJson) is not { } root)
        {
            return configurationJson;
        }

        var changed = false;
        foreach (var target in SecretTargets(provider, root))
        {
            if (target.Owner[target.Name] is not JsonValue value
                || !value.TryGetValue<string>(out var text)
                || string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            var transformed = transform(text);
            if (transformed == text)
            {
                continue;
            }

            target.Owner[target.Name] = transformed;
            changed = true;
        }

        return changed ? root.ToJsonString() : configurationJson;
    }

    private static Dictionary<string, string> StoredTargets(string provider, JsonObject stored)
    {
        var storedTargets = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var target in SecretTargets(provider, stored))
        {
            if (target.Owner[target.Name] is JsonValue value && value.TryGetValue<string>(out var text))
            {
                storedTargets[target.Path] = text;
            }
        }

        return storedTargets;
    }

    private static IEnumerable<SecretTarget> SecretTargets(string provider, JsonObject root) =>
        root.SelectMany(property => TargetsFor(provider, root, property.Key, property.Value));

    private static IEnumerable<SecretTarget> TargetsFor(
        string provider,
        JsonObject root,
        string propertyKey,
        JsonNode? propertyValue)
    {
        switch (provider.ToLowerInvariant())
        {
            case NtfyProvider:
                return string.Equals(propertyKey, PasswordField, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(propertyKey, TokenField, StringComparison.OrdinalIgnoreCase)
                    ? [new SecretTarget(root, propertyKey, propertyKey)]
                    : [];
            case WebhookProvider:
                return string.Equals(propertyKey, HeadersField, StringComparison.OrdinalIgnoreCase)
                    && propertyValue is JsonObject headers
                    ? headers.Select(child => new SecretTarget(headers, child.Key, propertyKey + "/" + child.Key))
                    : [];
            default:
                return [];
        }
    }

    private static JsonObject? ParseObject(string configurationJson)
    {
        try
        {
            return JsonNode.Parse(configurationJson) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
