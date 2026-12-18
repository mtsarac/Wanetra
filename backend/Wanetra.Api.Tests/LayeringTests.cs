using Wanetra.Application.Notifications;
using Wanetra.Domain;
using Wanetra.Infrastructure.Notifications;

namespace Wanetra.Api.Tests;

public class LayeringTests
{
    [Fact]
    public void Domain_declares_no_metrics_interfaces()
    {
        var metricsInterfaces = typeof(SpeedTestResult).Assembly.GetTypes()
            .Where(type => type.IsInterface && type.Name.EndsWith("Metrics", StringComparison.Ordinal));

        Assert.Empty(metricsInterfaces);
    }

    [Fact]
    public void Notification_providers_are_defined_in_infrastructure()
    {
        Assert.Equal("Wanetra.Infrastructure", typeof(NtfyNotificationProvider).Assembly.GetName().Name);
        Assert.Equal("Wanetra.Infrastructure", typeof(WebhookNotificationProvider).Assembly.GetName().Name);

        var implementations = typeof(INotificationProvider).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false }
                && typeof(INotificationProvider).IsAssignableFrom(type));

        Assert.Empty(implementations);
    }
}
