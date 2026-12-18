using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Wanetra.Application.Alerts;
using Wanetra.Application.Auth;
using Wanetra.Application.Probes;
using Wanetra.Api.Auth;
using Wanetra.Api.Endpoints;
using Prometheus;
using Wanetra.Api.Prometheus;
using Wanetra.Application;
using Wanetra.Infrastructure;
using Wanetra.Domain;
using Wanetra.Infrastructure.Persistence;
using Wanetra.Application.Maintenance;
using Wanetra.Application.Settings;

var builder = WebApplication.CreateBuilder(args);
var extraAllowedHosts = builder.Configuration["WANETRA_ALLOWED_HOSTS"];
if (!string.IsNullOrWhiteSpace(extraAllowedHosts))
{
    var configuredHosts = builder.Configuration["AllowedHosts"];
    builder.Configuration["AllowedHosts"] = string.IsNullOrWhiteSpace(configuredHosts)
        ? extraAllowedHosts
        : $"{configuredHosts};{extraAllowedHosts}";
}

var dataPath = Path.GetFullPath(
    builder.Configuration["WANETRA_DATA_PATH"] ?? "/data",
    builder.Environment.ContentRootPath);
builder.Services.AddSingleton<WanetraMetrics>();
builder.Services.AddSingleton<IPrometheusMetrics>(services => services.GetRequiredService<WanetraMetrics>());
builder.Services.AddSingleton<IProbeMetrics>(services => services.GetRequiredService<WanetraMetrics>());
builder.Services.AddSingleton<ILanMetrics>(services => services.GetRequiredService<WanetraMetrics>());
builder.Services.AddApplication();
builder.Services.AddInfrastructure(builder.Configuration, dataPath);

builder.Services.AddHealthChecks()
    .AddDbContextCheck<WanetraDbContext>("database", tags: ["ready"]);
builder.Services.AddOpenApi();

var app = builder.Build();

var metrics = app.Services.GetRequiredService<IPrometheusMetrics>();
await app.Services.InitializeDatabaseAsync();
await using (var scope = app.Services.CreateAsyncScope())
{
    var settingsService = scope.ServiceProvider.GetRequiredService<SettingsService>();
    await settingsService.InitializeAsync(CancellationToken.None);
}
await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<AuthService>().InitializeAsync(CancellationToken.None);
}
await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<ProbeTargetService>().EnsureDefaultsAsync(CancellationToken.None);
    // Whatever was open when Wanetra stopped cannot be followed up; the notification worker reports it.
    await scope.ServiceProvider.GetRequiredService<OutageService>().CloseInterruptedAsync(CancellationToken.None);
}
await using (var scope = app.Services.CreateAsyncScope())
{
    var results = scope.ServiceProvider.GetRequiredService<ISpeedTestResultRepository>();
    var alerts = scope.ServiceProvider.GetRequiredService<IAlertStateRepository>();
    if (await alerts.GetRuleAsync(CancellationToken.None) is null)
    {
        var now = scope.ServiceProvider.GetRequiredService<TimeProvider>().GetUtcNow().UtcDateTime;
        alerts.AddRule(new AlertRule
        {
            Name = "WAN health",
            Enabled = true,
            DownloadBaselineDropPercent = 30,
            ConsecutiveFailuresRequired = 3,
            ConsecutiveRecoveriesRequired = 2,
            CreatedAt = now,
            UpdatedAt = now,
        });
        await alerts.SaveChangesAsync(CancellationToken.None);
    }
    var alertEvaluationService = scope.ServiceProvider.GetRequiredService<AlertEvaluationService>();
    await alertEvaluationService.SynchronizeRuleStateAsync(
        await alerts.GetRuleAsync(CancellationToken.None),
        CancellationToken.None);

    metrics.Initialize(
        await results.FindLatestAsync(CancellationToken.None),
        await results.FindLatestSuccessfulAsync(CancellationToken.None),
        await alerts.GetOpenEventAsync(CancellationToken.None) is not null);
}

app.UseHttpMetrics();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseMiddleware<AuthMiddleware>();

app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });
app.MapOpenApi();
app.MapAuthEndpoints();
app.MapSettingsEndpoints();
app.MapWanetraMetrics("/metrics", app.Services.GetRequiredService<WanetraMetrics>().Registry);
app.MapSpeedTestEndpoints();
app.MapScheduleEndpoints();
app.MapBaselineEndpoints();
app.MapAlertEndpoints();
app.MapProbeEndpoints();
app.MapLanEndpoints();
app.MapNotificationEndpoints();
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
