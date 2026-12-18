using Wanetra.Application.Notifications;
using Wanetra.Domain;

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
        var implementations = typeof(INotificationProvider).Assembly.GetTypes()
            .Where(type => type is { IsClass: true, IsAbstract: false }
                && typeof(INotificationProvider).IsAssignableFrom(type));

        Assert.Empty(implementations);
    }
}
