namespace Wanetra.Api.Logging;

public static class LoggingSetup
{
    public const string FormatEnvironmentVariable = "WANETRA_LOG_FORMAT";
    public const string JsonFormat = "json";

    public static void Configure(ILoggingBuilder logging, IConfiguration configuration)
    {
        var format = configuration[FormatEnvironmentVariable];
        if (string.IsNullOrWhiteSpace(format))
        {
            return;
        }

        if (!string.Equals(format, JsonFormat, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"{FormatEnvironmentVariable} must be '{JsonFormat}' when set, but was '{format}'.");
        }

        logging.ClearProviders();
        logging.AddJsonConsole(options => options.IncludeScopes = true);
    }
}
