using System.Collections.Concurrent;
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
                if (state is IReadOnlyDictionary<string, object?> scope)
                {
                    recorder.Scopes.Enqueue(scope);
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
}
