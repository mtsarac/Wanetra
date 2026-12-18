namespace Wanetra.Application.Notifications;

public interface INotificationProvider
{
    string Name { get; }

    void ValidateConfiguration(string configurationJson);

    Task SendAsync(NotificationMessage message, string configurationJson, CancellationToken cancellationToken);
}
