namespace Wanetra.Application.Notifications;

public sealed class NotificationDeliveryException(string message, Exception innerException)
    : Exception(message, innerException);
