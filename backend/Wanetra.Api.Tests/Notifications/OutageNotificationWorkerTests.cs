using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Wanetra.Api.Tests.Probes;
using Wanetra.Application.Notifications;
using Wanetra.Application.Probes;
using Wanetra.Domain;

namespace Wanetra.Api.Tests.Notifications;

public class OutageNotificationWorkerTests
{
    [Fact]
    public async Task Queued_notifications_are_drained()
    {
        await using var factory = new ProbeApiFactory();
        await factory.AddWebhookDestinationAsync();
        var outageIds = new List<long>();
        await factory.WithDbAsync(async db =>
        {
            var now = factory.Time.GetUtcNow().UtcDateTime;
            var outages = Enumerable.Range(0, 2)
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

        var queue = factory.Services.GetRequiredService<Channel<OutageTransition>>();
        var worker = ActivatorUtilities.CreateInstance<OutageNotificationWorker>(factory.Services);
        foreach (var outageId in outageIds)
        {
            Assert.True(queue.Writer.TryWrite(new OutageTransition(NotificationTrigger.Opened, outageId)));
        }

        queue.Writer.TryComplete();
        await worker.DrainAsync();

        Assert.Equal(2, factory.Provider.Sent.Count);
    }

    [Fact]
    public async Task Stopping_the_worker_closes_the_queue()
    {
        await using var factory = new ProbeApiFactory();
        var queue = factory.Services.GetRequiredService<Channel<OutageTransition>>();
        var worker = ActivatorUtilities.CreateInstance<OutageNotificationWorker>(factory.Services);

        await worker.StopAsync(CancellationToken.None);

        Assert.False(queue.Writer.TryWrite(new OutageTransition(NotificationTrigger.Opened, 1)));
    }
}
