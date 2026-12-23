using System.Diagnostics.CodeAnalysis;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Wanetra.Application.Notifications;

public static class NotificationConfigurationJson
{
    public static void EnsureUnambiguous(string configurationJson)
    {
        if (TryFindDuplicatePropertyName(configurationJson, out var duplicate))
        {
            throw new ArgumentException($"Duplicate JSON property name '{duplicate}'.");
        }
    }

    public static string DeduplicateExact(string configurationJson)
    {
        if (!TryFindDuplicatePropertyName(configurationJson, out _))
        {
            return configurationJson;
        }

        try
        {
            using var document = JsonDocument.Parse(configurationJson);
            return Convert(document.RootElement).ToJsonString();
        }
        catch (JsonException)
        {
            return configurationJson;
        }
    }

    private static JsonNode Convert(JsonElement element) =>
        element.ValueKind == JsonValueKind.Object ? DeduplicateObject(element) : JsonValue.Create(element.Clone())!;

    private static JsonObject DeduplicateObject(JsonElement element)
    {
        var names = new HashSet<string>();
        var kept = new List<KeyValuePair<string, JsonNode?>>();
        foreach (var property in element.EnumerateObject().Reverse())
        {
            if (names.Add(property.Name))
            {
                kept.Add(new(property.Name, Convert(property.Value)));
            }
        }

        kept.Reverse();
        return new JsonObject(kept);
    }

    private static bool TryFindDuplicatePropertyName(string configurationJson, [NotNullWhen(true)] out string? duplicate)
    {
        duplicate = null;
        if (string.IsNullOrWhiteSpace(configurationJson))
        {
            return false;
        }

        try
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(configurationJson));
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
            {
                return false;
            }

            duplicate = FindDuplicatePropertyName(ref reader);
            return duplicate is not null;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static string? FindDuplicatePropertyName(ref Utf8JsonReader reader)
    {
        var names = new HashSet<string>();
        while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
        {
            var name = reader.GetString()!;
            reader.Read();
            var nested = reader.TokenType switch
            {
                JsonTokenType.StartObject => FindDuplicatePropertyName(ref reader),
                JsonTokenType.StartArray => FindDuplicatePropertyNameInArray(ref reader),
                _ => null,
            };
            if (nested is not null)
            {
                return nested;
            }

            if (!names.Add(name))
            {
                return name;
            }
        }

        return null;
    }

    private static string? FindDuplicatePropertyNameInArray(ref Utf8JsonReader reader)
    {
        while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
        {
            var nested = reader.TokenType switch
            {
                JsonTokenType.StartObject => FindDuplicatePropertyName(ref reader),
                JsonTokenType.StartArray => FindDuplicatePropertyNameInArray(ref reader),
                _ => null,
            };
            if (nested is not null)
            {
                return nested;
            }
        }

        return null;
    }
}
