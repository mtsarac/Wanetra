using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Wanetra.Api.Logging;
using Wanetra.Application.Notifications;
using Wanetra.Infrastructure.Notifications;

namespace Wanetra.Api.Tests;

[Collection("ConsoleOutput")]
public class NotificationLoggingTests
{
    private const string UrlSecret = "synthetic-secret-7f3a9c";

    [Theory]
    [InlineData("", "ntfy")]
    [InlineData("", "webhook")]
    [InlineData(LoggingSetup.JsonFormat, "ntfy")]
    [InlineData(LoggingSetup.JsonFormat, "webhook")]
    public async Task Notification_url_path_never_reaches_the_logs(string logFormat, string providerName)
    {
        var output = new StringWriter();
        var originalOutput = Console.Out;
        Console.SetOut(output);
        try
        {
            await using var factory = new NotificationLoggingFactory(logFormat);
            using var scope = factory.Services.CreateScope();
            var provider = scope.ServiceProvider.GetServices<INotificationProvider>()
                .Single(candidate => candidate.Name == providerName);
            var configuration = providerName == "ntfy"
                ? $$"""{"serverUrl":"http://127.0.0.1:9/{{UrlSecret}}","topic":"wanetra"}"""
                : $$"""{"url":"http://127.0.0.1:9/{{UrlSecret}}"}""";

            await provider.SendAsync(
                new NotificationMessage("title", "body", "degradation", DateTime.UnixEpoch, null, null, null),
                configuration,
                CancellationToken.None);
        }
        finally
        {
            Console.SetOut(originalOutput);
        }

        var logs = output.ToString();
        Assert.DoesNotContain(UrlSecret, logs, StringComparison.Ordinal);
        Assert.Contains($"{providerName} notification finished with status 200", logs, StringComparison.Ordinal);
    }

    private sealed class NotificationLoggingFactory(string logFormat) : WanetraApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(LoggingSetup.FormatEnvironmentVariable, logFormat);
            builder.UseSetting("Logging:Console:LogLevel:System.Net.Http", "Trace");
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient<NtfyNotificationProvider>()
                    .ConfigurePrimaryHttpMessageHandler(() => new SuccessfulHandler());
                services.AddHttpClient<WebhookNotificationProvider>()
                    .ConfigurePrimaryHttpMessageHandler(() => new SuccessfulHandler());
            });
        }
    }

    private sealed class SuccessfulHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
    }
}

[CollectionDefinition("ConsoleOutput")]
public sealed class ConsoleOutputCollection;
