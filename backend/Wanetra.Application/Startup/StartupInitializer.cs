using Microsoft.Extensions.DependencyInjection;
using Wanetra.Application.Alerts;
using Wanetra.Application.Auth;
using Wanetra.Application.Probes;
using Wanetra.Application.Settings;
using Wanetra.Application.SpeedTests;
using Wanetra.Domain;

namespace Wanetra.Application.Startup;

public sealed class StartupInitializer(
    IServiceScopeFactory scopeFactory,
    ISpeedTestMetrics metrics,
    TimeProvider timeProvider)
{
    private const string AlertRuleName = "WAN health";
    private const int DownloadBaselineDropPercent = 30;
    private const int ConsecutiveFailuresRequired = 3;
    private const int ConsecutiveRecoveriesRequired = 2;

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<SettingsService>().InitializeAsync(cancellationToken);
        }

        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<AuthService>().InitializeAsync(cancellationToken);
        }

        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ProbeTargetService>().EnsureDefaultsAsync(cancellationToken);
            await scope.ServiceProvider.GetRequiredService<OutageService>().CloseInterruptedAsync(cancellationToken);
        }

        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            var results = scope.ServiceProvider.GetRequiredService<ISpeedTestResultRepository>();
            var alerts = scope.ServiceProvider.GetRequiredService<IAlertStateRepository>();
            if (await alerts.GetRuleAsync(cancellationToken) is null)
            {
                var now = timeProvider.GetUtcNow().UtcDateTime;
                alerts.AddRule(new AlertRule
                {
                    Name = AlertRuleName,
                    Enabled = true,
                    DownloadBaselineDropPercent = DownloadBaselineDropPercent,
                    ConsecutiveFailuresRequired = ConsecutiveFailuresRequired,
                    ConsecutiveRecoveriesRequired = ConsecutiveRecoveriesRequired,
                    CreatedAt = now,
                    UpdatedAt = now,
                });
                await alerts.SaveChangesAsync(cancellationToken);
            }

            var alertEvaluationService = scope.ServiceProvider.GetRequiredService<AlertEvaluationService>();
            await alertEvaluationService.SynchronizeRuleStateAsync(
                await alerts.GetRuleAsync(cancellationToken),
                cancellationToken);

            metrics.Initialize(
                await results.FindLatestAsync(cancellationToken),
                await results.FindLatestSuccessfulAsync(cancellationToken),
                await alerts.GetOpenEventAsync(cancellationToken) is not null);
        }
    }
}
