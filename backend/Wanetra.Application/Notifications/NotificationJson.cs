using System.Text.Json.Nodes;

namespace Wanetra.Application.Notifications;

public static class NotificationJson
{
    public static bool IsBlank(JsonNode? value) =>
        value is null
        || value is JsonValue jsonValue
            && jsonValue.TryGetValue<string>(out var text)
            && string.IsNullOrWhiteSpace(text);
}
