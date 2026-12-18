using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wanetra.Application.Probes;

namespace Wanetra.Application.Notifications;

public sealed class OutageNotificationWorker(
    Channel<OutageTransition> notifications,
    IServiceScopeFactory scopeFactory,
    ILogger<OutageNotificationWorker> logger) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => DrainAsync();

    public async Task DrainAsync()
    {
        while (await notifications.Reader.WaitToReadAsync(CancellationToken.None))
        {
            while (notifications.Reader.TryRead(out var transition))
            {
                await DispatchAsync(transition);
            }
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        notifications.Writer.TryComplete();
        await base.StopAsync(cancellationToken);
    }

    private async Task DispatchAsync(OutageTransition transition)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider
                .GetRequiredService<NotificationDispatcher>()
                .DispatchOutageAsync(transition.Trigger, transition.OutageId, CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Outage notification dispatch failed; the retry worker will try again");
        }
    }
}
