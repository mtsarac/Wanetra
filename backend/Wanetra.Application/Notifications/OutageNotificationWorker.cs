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
    private readonly CancellationTokenSource deadline = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (await notifications.Reader.WaitToReadAsync(deadline.Token))
            {
                while (notifications.Reader.TryRead(out var transition))
                {
                    if (deadline.IsCancellationRequested)
                    {
                        return;
                    }

                    await DispatchAsync(transition, deadline.Token);
                }
            }
        }
        catch (OperationCanceledException) when (deadline.IsCancellationRequested)
        {
        }
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        using var registration = cancellationToken.Register(deadline.Cancel);
        notifications.Writer.TryComplete();
        await base.StopAsync(cancellationToken);
    }

    private async Task DispatchAsync(OutageTransition transition, CancellationToken cancellationToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            await scope.ServiceProvider
                .GetRequiredService<NotificationDispatcher>()
                .DispatchOutageAsync(transition.Trigger, transition.OutageId, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning("Outage notification dispatch cancelled during shutdown; the retry worker will try again");
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Outage notification dispatch failed; the retry worker will try again");
        }
    }
}
