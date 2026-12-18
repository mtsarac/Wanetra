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

    private readonly record struct SecretTarget(JsonObject Owner, string Name);

    public string Protect(string provider, string configurationJson) =>
        Transform(provider, configurationJson, secretProtector.Protect);

    public string ProtectKeepingProtectedValues(string provider, string configurationJson) =>
        Transform(provider, configurationJson, ProtectValue);

    private string ProtectValue(string text) =>
        text.StartsWith(NotificationSecretFormat.ProtectedPrefix, StringComparison.Ordinal)
            ? text
            : secretProtector.Protect(text);

    public string Unprotect(string provider, string configurationJson) =>
        Transform(provider, configurationJson, secretProtector.Unprotect);

    public bool HasProtectedValue(string provider, string configurationJson)
    {
        if (string.IsNullOrWhiteSpace(configurationJson)
            || ParseObject(configurationJson) is not { } root)
        {
            return false;
        }

        return SecretTargets(provider, root).Any(target =>
            target.Owner[target.Name] is JsonValue value
            && value.TryGetValue<string>(out var text)
            && text.StartsWith(NotificationSecretFormat.ProtectedPrefix, StringComparison.Ordinal));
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
                .SelectMany(headers => headers.Select(child => new SecretTarget(headers, child.Key))),
            _ => Enumerable.Empty<SecretTarget>(),
        };

    private static IEnumerable<SecretTarget> NamedTargets(JsonObject owner, string name) =>
        owner
            .Where(property => string.Equals(property.Key, name, StringComparison.OrdinalIgnoreCase))
            .Select(property => new SecretTarget(owner, property.Key));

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
