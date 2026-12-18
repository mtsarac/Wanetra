using Wanetra.Application.Probes;

namespace Wanetra.Api.Tests.Probes;

public class MonitoringStartCacheTests
{
    [Fact]
    public async Task The_action_runs_only_once_across_calls()
    {
        var cache = new MonitoringStartCache();
        var runs = 0;

        for (var i = 0; i < 3; i++)
        {
            await cache.RunOnceAsync(
                _ =>
                {
                    runs++;
                    return Task.CompletedTask;
                },
                CancellationToken.None);
        }

        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task Concurrent_callers_run_the_action_once()
    {
        var cache = new MonitoringStartCache();
        var runs = 0;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var calls = Enumerable.Range(0, 8)
            .Select(_ => cache.RunOnceAsync(
                async _ =>
                {
                    Interlocked.Increment(ref runs);
                    await release.Task;
                },
                CancellationToken.None))
            .ToList();

        release.SetResult();
        await Task.WhenAll(calls);

        Assert.Equal(1, runs);
    }

    [Fact]
    public async Task A_failed_action_runs_again_on_the_next_call()
    {
        var cache = new MonitoringStartCache();
        var runs = 0;

        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.RunOnceAsync(
            _ =>
            {
                runs++;
                throw new InvalidOperationException("boom");
            },
            CancellationToken.None));
        await cache.RunOnceAsync(
            _ =>
            {
                runs++;
                return Task.CompletedTask;
            },
            CancellationToken.None);

        Assert.Equal(2, runs);
    }
}
