using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Wanetra.Application.Probes;
using Wanetra.Application.SpeedTests;

namespace Wanetra.Application.Scheduling;

public sealed class ScheduleWorker(
    IServiceScopeFactory scopeFactory,
    TimeProvider timeProvider,
    ScheduleChangeSignal changeSignal,
    SpeedTestCoordinator coordinator,
    ConnectivityState connectivity,
    ILogger<ScheduleWorker> logger) : BackgroundService
{
    private static readonly TimeSpan MaxWait = TimeSpan.FromHours(24);
    private static readonly TimeSpan LookupRetryDelay = TimeSpan.FromMinutes(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var (next, lookupFailed) = await GetNextRunAsync(stoppingToken);
            if (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            if (lookupFailed)
            {
                await WaitForDueOrChangeAsync(LookupRetryDelay, stoppingToken);
                continue;
            }

            if (next is null)
            {
                await WaitForChangeAsync(stoppingToken);
                continue;
            }

            var delay = next.Value - timeProvider.GetUtcNow().UtcDateTime;
            if (delay <= TimeSpan.Zero)
            {
                continue;
            }

            if (!await WaitForDueOrChangeAsync(delay, stoppingToken))
            {
                continue;
            }

            if (stoppingToken.IsCancellationRequested)
            {
                break;
            }

            // A speed test during an outage only measures the outage, and its failure would count against the alert rule.
            if (connectivity.OutageOpen)
            {
                logger.LogInformation("Scheduled speed test skipped because the connection is down");
                continue;
            }

            try
            {
                _ = coordinator.TryStart(SpeedTestTrigger.Scheduled, stoppingToken);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Scheduled speed test failed to start");
            }
        }
    }

    private async Task<(DateTime? Next, bool LookupFailed)> GetNextRunAsync(CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var schedule = scope.ServiceProvider.GetRequiredService<ScheduleService>();
            var settings = await schedule.GetAsync(stoppingToken);
            if (!settings.Enabled)
            {
                return (null, false);
            }

            var calculator = scope.ServiceProvider.GetRequiredService<ScheduleCalculator>();
            var runs = calculator.GetNextRuns(settings, timeProvider.GetUtcNow().UtcDateTime, 1);
            return (runs.Count > 0 ? runs[0] : null, false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return (null, false);
        }
        catch (ArgumentException ex)
        {
            logger.LogWarning(ex, "Ignoring invalid schedule settings");
            return (null, false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Scheduled speed test lookup failed");
            return (null, true);
        }
    }

    private async Task WaitForChangeAsync(CancellationToken stoppingToken)
    {
        try
        {
            await changeSignal.WaitAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task<bool> WaitForDueOrChangeAsync(TimeSpan delay, CancellationToken stoppingToken)
    {
        var wait = delay > MaxWait ? MaxWait : delay;
        try
        {
            var signalTask = changeSignal.WaitAsync(stoppingToken);
            var delayTask = Task.Delay(wait, timeProvider, stoppingToken);
            var completed = await Task.WhenAny(signalTask, delayTask);
            if (!ReferenceEquals(completed, delayTask))
            {
                return false;
            }

            await delayTask;
            return delay <= MaxWait;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
    }
}
