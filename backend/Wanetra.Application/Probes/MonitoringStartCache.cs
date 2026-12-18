namespace Wanetra.Application.Probes;

public sealed class MonitoringStartCache
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private bool isRemembered;

    private bool IsRemembered => Volatile.Read(ref isRemembered);

    public async Task RunOnceAsync(Func<CancellationToken, Task> action, CancellationToken cancellationToken)
    {
        if (IsRemembered)
        {
            return;
        }

        await gate.WaitAsync(cancellationToken);
        try
        {
            if (IsRemembered)
            {
                return;
            }

            await action(cancellationToken);
            Volatile.Write(ref isRemembered, true);
        }
        finally
        {
            gate.Release();
        }
    }
}
