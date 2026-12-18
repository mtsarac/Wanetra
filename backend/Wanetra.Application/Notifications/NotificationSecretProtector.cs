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

    public string Protect(string provider, string configurationJson) =>
        Transform(provider, configurationJson, ProtectValue);

    public string Unprotect(string provider, string configurationJson) =>
        Transform(provider, configurationJson, secretProtector.Unprotect);

    public string Clear(string provider, string configurationJson) =>
        Transform(provider, configurationJson, _ => string.Empty);

    private string ProtectValue(string text)
    {
        if (!secretProtector.IsProtected(text))
        {
            return secretProtector.Protect(text);
        }

        try
        {
            secretProtector.Unprotect(text);
            return text;
        }
        catch (InvalidOperationException)
        {
            return secretProtector.Protect(text);
        }
    }

    private string Transform(string provider, string configurationJson, Func<string, string> transform)
    {
        if (string.IsNullOrWhiteSpace(configurationJson))
        {
            return configurationJson;
        }

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(configurationJson);
        }
        catch (JsonException)
        {
            return configurationJson;
        }

        if (node is not JsonObject root)
        {
            return configurationJson;
        }

        var changed = false;
        switch (provider.ToLowerInvariant())
        {
            case NtfyProvider:
                changed = TransformValue(root, PasswordField, transform);
                changed |= TransformValue(root, TokenField, transform);
                break;
            case WebhookProvider:
                changed = TransformHeaders(root, transform);
                break;
            default:
                return configurationJson;
        }

        return changed ? root.ToJsonString() : configurationJson;
    }

    private bool TransformHeaders(JsonObject root, Func<string, string> transform)
    {
        if (Find(root, HeadersField) is not JsonObject headers)
        {
            return false;
        }

        var changed = false;
        foreach (var name in headers.Select(property => property.Key).ToList())
        {
            changed |= TransformValue(headers, name, transform);
        }

        return changed;
    }

    private static bool TransformValue(JsonObject target, string name, Func<string, string> transform)
    {
        var property = target.FirstOrDefault(candidate =>
            string.Equals(candidate.Key, name, StringComparison.OrdinalIgnoreCase));
        if (property.Key is null
            || property.Value is not JsonValue value
            || !value.TryGetValue<string>(out var text)
            || string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var transformed = transform(text);
        if (transformed == text)
        {
            return false;
        }

        target[property.Key] = transformed;
        return true;
    }

    private static JsonNode? Find(JsonObject target, string name) =>
        target.FirstOrDefault(property =>
            string.Equals(property.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
}
