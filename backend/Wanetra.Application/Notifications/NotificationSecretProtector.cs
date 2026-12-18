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

    public string Protect(string provider, string configurationJson, string? storedConfigurationJson, bool storedSecretsUnreadable)
    {
        if (string.IsNullOrWhiteSpace(configurationJson) || ParseObject(configurationJson) is not { } root)
        {
            return configurationJson;
        }

        if (!storedSecretsUnreadable
            || string.IsNullOrWhiteSpace(storedConfigurationJson)
            || ParseObject(storedConfigurationJson) is not { } stored)
        {
            return Transform(provider, configurationJson, secretProtector.Protect);
        }

        var storedValues = StoredValues(provider, stored);
        var changed = false;
        foreach (var target in SecretTargets(provider, root))
        {
            if (target.Owner[target.Name] is not JsonValue value
                || !value.TryGetValue<string>(out var text)
                || string.IsNullOrWhiteSpace(text)
                || (storedValues.TryGetValue(target.Path, out var storedText) && storedText == text))
            {
                continue;
            }

            target.Owner[target.Name] = secretProtector.Protect(text);
            changed = true;
        }

        return changed ? root.ToJsonString() : configurationJson;
    }

    public string Unprotect(string provider, string configurationJson) =>
        Transform(provider, configurationJson, secretProtector.Unprotect);

    public bool RetainsUnreadableSecret(string provider, string configurationJson, string? storedConfigurationJson)
    {
        if (string.IsNullOrWhiteSpace(configurationJson)
            || string.IsNullOrWhiteSpace(storedConfigurationJson)
            || ParseObject(configurationJson) is not { } root
            || ParseObject(storedConfigurationJson) is not { } stored)
        {
            return false;
        }

        var storedValues = StoredValues(provider, stored);
        return SecretTargets(provider, root).Any(target =>
            target.Owner[target.Name] is JsonValue value
            && value.TryGetValue<string>(out var text)
            && storedValues.TryGetValue(target.Path, out var storedText)
            && storedText == text);
    }

    private static Dictionary<string, string> StoredValues(string provider, JsonObject stored)
    {
        var storedValues = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var target in SecretTargets(provider, stored))
        {
            if (target.Owner[target.Name] is JsonValue value && value.TryGetValue<string>(out var text))
            {
                storedValues[target.Path] = text;
            }
        }

        return storedValues;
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

    private static IEnumerable<SecretTarget> SecretTargets(string provider, JsonObject root) =>
        provider.ToLowerInvariant() switch
        {
            NtfyProvider => NamedTargets(root, PasswordField)
                .Concat(NamedTargets(root, TokenField)),
            WebhookProvider => root
                .Where(property => string.Equals(property.Key, HeadersField, StringComparison.OrdinalIgnoreCase))
                .Select(property => property.Value)
                .OfType<JsonObject>()
                .SelectMany(headers => headers.Select(child => new SecretTarget(headers, child.Key, child.Key))),
            _ => Enumerable.Empty<SecretTarget>(),
        };

    private static IEnumerable<SecretTarget> NamedTargets(JsonObject owner, string name) =>
        owner
            .Where(property => string.Equals(property.Key, name, StringComparison.OrdinalIgnoreCase))
            .Select(property => new SecretTarget(owner, property.Key, property.Key));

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
