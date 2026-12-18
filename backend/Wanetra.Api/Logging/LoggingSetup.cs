namespace Wanetra.Api.Logging;

public static class LoggingSetup
{
    public const string FormatEnvironmentVariable = "WANETRA_LOG_FORMAT";
    public const string JsonFormat = "json";

    private static readonly string[] NotificationHttpClientCategories =
    [
        "System.Net.Http.HttpClient.NtfyNotificationProvider",
        "System.Net.Http.HttpClient.WebhookNotificationProvider",
    ];

    public static void Configure(ILoggingBuilder logging, IConfiguration configuration)
    {
        foreach (var category in NotificationHttpClientCategories)
        {
            logging.AddFilter(category, LogLevel.Warning);
        }

        var format = configuration[FormatEnvironmentVariable];
        if (string.IsNullOrWhiteSpace(format))
        {
            return;
        }

        if (!string.Equals(format, JsonFormat, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"{FormatEnvironmentVariable} accepts only '{JsonFormat}'; leave it empty for plain text.");
        }

        logging.ClearProviders();
        logging.AddJsonConsole(options => options.IncludeScopes = true);
    }
}
