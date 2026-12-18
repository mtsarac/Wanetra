using System.Text.Json.Nodes;

namespace Wanetra.Application.Notifications;

public interface INotificationProvider
{
    string Name { get; }

    void ValidateConfiguration(string configurationJson);

    bool IsUnconfigured(JsonObject configuration);

    Task SendAsync(NotificationMessage message, string configurationJson, CancellationToken cancellationToken);
}
