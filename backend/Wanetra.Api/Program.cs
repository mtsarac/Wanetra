using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Diagnostics;
using Wanetra.Application.Alerts;
using Wanetra.Application.Auth;
using Wanetra.Application.Probes;
using Wanetra.Api.Auth;
using Wanetra.Api.Endpoints;
using Prometheus;
using Wanetra.Api.Contracts;
using Wanetra.Api.Prometheus;
using Wanetra.Application;
using Wanetra.Infrastructure;
using Wanetra.Domain;
using Wanetra.Infrastructure.Persistence;
using Wanetra.Application.Maintenance;
using Wanetra.Application.Settings;

const string allowedHostsKey = "AllowedHosts";
const string allowedHostsEnvironmentVariable = "WANETRA_ALLOWED_HOSTS";

static string StripPort(string host)
{
    var colon = host.LastIndexOf(':');
    if (colon <= 0)
    {
        return host;
    }

    var port = host[(colon + 1)..];
    if (port.Length == 0 || !port.All(char.IsAsciiDigit))
    {
        return host;
    }

    var name = host[..colon];
    return name.Contains(':') && !name.StartsWith('[') ? host : name;
}

var builder = WebApplication.CreateBuilder(args);
var extraAllowedHosts = builder.Configuration[allowedHostsEnvironmentVariable]
    ?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .Select(StripPort)
    .ToArray();
if (extraAllowedHosts is { Length: > 0 })
{
    var configuredHosts = builder.Configuration[allowedHostsKey];
    var hosts = string.Join(';', extraAllowedHosts);
    builder.Configuration[allowedHostsKey] = string.IsNullOrWhiteSpace(configuredHosts)
        ? hosts
        : $"{configuredHosts};{hosts}";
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
app.Use(async (context, next) =>
{
    var requestId = context.TraceIdentifier;
    context.Response.OnStarting(() =>
    {
        context.Response.Headers[ApiHeaders.RequestId] = requestId;
        return Task.CompletedTask;
    });
    await next(context);
});
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    var requestId = context.TraceIdentifier;
    context.RequestServices.GetRequiredService<ILogger<Program>>()
        .LogError(exception, "Unhandled exception for request {RequestId}", requestId);
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;

    await context.Response.WriteAsJsonAsync(new ApiError("internal_error", "An unexpected error occurred."));
}));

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
