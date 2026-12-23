using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Console;
using Microsoft.Extensions.Options;
using Wanetra.Api.Contracts;
using Wanetra.Api.Logging;

namespace Wanetra.Api.Tests;

[Collection("ConsoleOutput")]
public class RequestLoggingTests
{
    [Fact]
    public async Task Request_id_header_is_carried_in_the_log_scope()
    {
        var recorder = new ScopeRecorder();
        await using var factory = new ScopeRecordingFactory(recorder);
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/auth/status");

        Assert.True(response.Headers.TryGetValues(ApiHeaders.RequestId, out var values));
        var requestId = Assert.Single(values);
        Assert.Contains(recorder.Scopes, scope =>
            scope.TryGetValue("RequestId", out var value) && (string?)value == requestId);
    }

    [Fact]
    public async Task Json_log_format_selects_the_json_console_formatter_with_scopes()
    {
        await using var factory = new LogFormatFactory(LoggingSetup.JsonFormat);

        var loggerOptions = factory.Services.GetRequiredService<IOptionsMonitor<ConsoleLoggerOptions>>().CurrentValue;
        var formatterOptions = factory.Services.GetRequiredService<IOptionsMonitor<JsonConsoleFormatterOptions>>().CurrentValue;

        Assert.Equal(ConsoleFormatterNames.Json, loggerOptions.FormatterName);
        Assert.True(formatterOptions.IncludeScopes);
    }

    [Fact]
    public async Task Plain_text_stays_the_default_log_format()
    {
        await using var factory = new LogFormatFactory(string.Empty);

        var loggerOptions = factory.Services.GetRequiredService<IOptionsMonitor<ConsoleLoggerOptions>>().CurrentValue;

        Assert.NotEqual(ConsoleFormatterNames.Json, loggerOptions.FormatterName);
    }

    [Fact]
    public async Task Json_output_carries_the_request_id()
    {
        var output = new StringWriter();
        var originalOutput = Console.Out;
        Console.SetOut(output);
        string requestId;
        try
        {
            await using var factory = new LogFormatFactory(LoggingSetup.JsonFormat);
            using var client = factory.CreateClient();

            var response = await client.GetAsync("/api/auth/status");

            Assert.True(response.Headers.TryGetValues(ApiHeaders.RequestId, out var values));
            requestId = Assert.Single(values);
        }
        finally
        {
            Console.SetOut(originalOutput);
        }

        var lines = output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Contains(lines, line => HasRequestIdScope(line, requestId));
    }

    [Fact]
    public void Unknown_log_format_is_rejected()
    {
        var services = new ServiceCollection();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                [LoggingSetup.FormatEnvironmentVariable] = "xml"
            })
            .Build();

        var error = Assert.Throws<InvalidOperationException>(
            () => services.AddLogging(logging => LoggingSetup.Configure(logging, configuration)));

        Assert.Contains(LoggingSetup.FormatEnvironmentVariable, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("xml", error.Message, StringComparison.Ordinal);
    }

    private sealed class ScopeRecordingFactory(ScopeRecorder recorder) : WanetraApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddSingleton<ILoggerProvider>(recorder));
        }
    }

    private sealed class LogFormatFactory(string format) : WanetraApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.UseSetting(LoggingSetup.FormatEnvironmentVariable, format);
            builder.UseSetting("Logging:LogLevel:Microsoft.AspNetCore", "Information");
        }
    }

    private sealed class ScopeRecorder : ILoggerProvider
    {
        public ConcurrentQueue<IReadOnlyDictionary<string, object?>> Scopes { get; } = new();

        public ILogger CreateLogger(string categoryName) => new ScopeLogger(this);

        public void Dispose()
        {
        }

        private sealed class ScopeLogger(ScopeRecorder recorder) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull
            {
                switch (state)
                {
                    case IReadOnlyDictionary<string, object?> dictionary:
                        recorder.Scopes.Enqueue(dictionary);
                        break;
                    case IReadOnlyList<KeyValuePair<string, object?>> pairs:
                        recorder.Scopes.Enqueue(pairs.ToDictionary(pair => pair.Key, pair => pair.Value));
                        break;
                }

                return null;
            }

            public bool IsEnabled(LogLevel logLevel) => false;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
            }
        }
    }

    private static bool HasRequestIdScope(string line, string requestId)
    {
        if (!line.StartsWith('{'))
        {
            return false;
        }

        try
        {
            using var document = JsonDocument.Parse(line);
            return document.RootElement.TryGetProperty("Scopes", out var scopes)
                && scopes.EnumerateArray().Any(scope =>
                    scope.TryGetProperty("RequestId", out var id) && id.GetString() == requestId);
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
