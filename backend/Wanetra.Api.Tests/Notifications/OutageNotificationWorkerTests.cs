using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Wanetra.Api.Tests.Probes;
using Wanetra.Application.Notifications;
using Wanetra.Application.Probes;
using Wanetra.Domain;
using Wanetra.Infrastructure.Persistence;

namespace Wanetra.Api.Tests.Notifications;

public class OutageNotificationWorkerTests
{
    [Fact]
    public async Task A_running_worker_drains_accepted_notifications_before_StopAsync_returns()
    {
        await using var factory = new ProbeApiFactory();
        await factory.AddWebhookDestinationAsync();
        var outageIds = await AddActiveOutagesAsync(factory, 2);
        factory.Provider.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var queue = factory.Services.GetRequiredService<Channel<OutageTransition>>();
        var worker = ActivatorUtilities.CreateInstance<OutageNotificationWorker>(factory.Services);
        await worker.StartAsync(CancellationToken.None);
        foreach (var outageId in outageIds)
        {
            Assert.True(queue.Writer.TryWrite(new OutageTransition(NotificationTrigger.Opened, outageId)));
        }

        await factory.Provider.Entered.Task;

        var stop = worker.StopAsync(CancellationToken.None);
        Assert.False(stop.IsCompleted);

        factory.Provider.Gate.SetResult();
        await stop;

        Assert.Equal(2, factory.Provider.Sent.Count);
    }

    [Fact]
    public async Task An_expiring_host_token_stops_dispatch_and_leaves_both_notices_for_the_retry_worker()
    {
        await using var factory = new ProbeApiFactory();
        await factory.AddWebhookDestinationAsync();
        var outageIds = await AddActiveOutagesAsync(factory, 2);
        factory.Provider.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var queue = factory.Services.GetRequiredService<Channel<OutageTransition>>();
        var worker = ActivatorUtilities.CreateInstance<OutageNotificationWorker>(factory.Services);
        await worker.StartAsync(CancellationToken.None);
        foreach (var outageId in outageIds)
        {
            Assert.True(queue.Writer.TryWrite(new OutageTransition(NotificationTrigger.Opened, outageId)));
        }

        await factory.Provider.Entered.Task;

        using var host = new CancellationTokenSource();
        var stop = worker.StopAsync(host.Token);
        host.Cancel();
        try
        {
            await worker.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10));
        }
        finally
        {
            factory.Provider.Gate.SetResult();
        }

        await stop;

        Assert.Empty(factory.Provider.Sent);
        var delivered = await factory.WithScopeAsync(async services =>
            await services.GetRequiredService<WanetraDbContext>().NotificationDeliveries
                .CountAsync(delivery => delivery.Status == NotificationDeliveryStatus.Delivered));
        Assert.Equal(0, delivered);
        var eligible = await factory.WithScopeAsync(async services =>
            await services.GetRequiredService<IAlertStateRepository>().GetPendingNotificationOutagesAsync(CancellationToken.None));
        Assert.Equal(outageIds.Order(), eligible.Select(outage => outage.Id).Order());
    }

    [Fact]
    public async Task The_shutdown_deadline_cancels_dispatch_and_leaves_the_notice_pending()
    {
        await using var factory = new ProbeApiFactory();
        await factory.AddWebhookDestinationAsync();
        var outageIds = await AddActiveOutagesAsync(factory, 2);
        factory.Provider.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var queue = factory.Services.GetRequiredService<Channel<OutageTransition>>();
        var worker = ActivatorUtilities.CreateInstance<OutageNotificationWorker>(factory.Services);
        await worker.StartAsync(CancellationToken.None);
        foreach (var outageId in outageIds)
        {
            Assert.True(queue.Writer.TryWrite(new OutageTransition(NotificationTrigger.Opened, outageId)));
        }

        await factory.Provider.Entered.Task;

        using var deadline = new CancellationTokenSource();
        deadline.Cancel();
        await worker.StopAsync(deadline.Token);
        await worker.ExecuteTask!;

        Assert.Empty(factory.Provider.Sent);
        Assert.Equal(1, factory.Provider.Attempts);
        var pending = await factory.WithScopeAsync(async services =>
            await services.GetRequiredService<WanetraDbContext>().NotificationDeliveries
                .CountAsync(delivery => delivery.Status == NotificationDeliveryStatus.Pending));
        Assert.Equal(1, pending);
    }

    [Fact]
    public async Task Stopping_a_worker_that_never_started_closes_the_queue()
    {
        await using var factory = new ProbeApiFactory();
        var queue = factory.Services.GetRequiredService<Channel<OutageTransition>>();
        var worker = ActivatorUtilities.CreateInstance<OutageNotificationWorker>(factory.Services);

        await worker.StopAsync(CancellationToken.None);

        Assert.False(queue.Writer.TryWrite(new OutageTransition(NotificationTrigger.Opened, 1)));
    }

    private static async Task<List<long>> AddActiveOutagesAsync(ProbeApiFactory factory, int count)
    {
        var outageIds = new List<long>();
        await factory.WithDbAsync(async db =>
        {
            var now = factory.Time.GetUtcNow().UtcDateTime;
            var outages = Enumerable.Range(0, count)
                .Select(index => new Outage
                {
                    StartedAt = now.AddMinutes(-index),
                    Status = OutageStatus.Active,
                    Scope = OutageScope.Wan,
                    Reason = $"outage {index}",
                    LastObservedAt = now,
                })
                .ToList();
            db.Outages.AddRange(outages);
            await db.SaveChangesAsync();
            outageIds.AddRange(outages.Select(outage => outage.Id));
        });
        return outageIds;
    }
}
