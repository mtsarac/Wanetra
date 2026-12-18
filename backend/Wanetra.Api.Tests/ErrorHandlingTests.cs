using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Wanetra.Api.Contracts;
using Wanetra.Domain;

namespace Wanetra.Api.Tests;

public class ErrorHandlingTests
{
    [Fact]
    public async Task Unhandled_exception_returns_api_error_with_request_id()
    {
        var logs = new RecordingLoggerProvider();
        await using var factory = new FailingOutageApiFactory(logs);
        var client = factory.CreateClient();

        var response = await client.GetAsync("/api/outages");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ApiError>();
        Assert.NotNull(error);
        Assert.Equal("internal_error", error.Code);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));

        Assert.True(response.Headers.TryGetValues(ApiHeaders.RequestId, out var values));
        var requestId = Assert.Single(values);
        Assert.False(string.IsNullOrWhiteSpace(requestId));
        Assert.Contains(logs.Entries, entry =>
            entry.Level == LogLevel.Error &&
            entry.Message.Contains(requestId, StringComparison.Ordinal) &&
            entry.Exception is InvalidOperationException);
    }

    private sealed class FailingOutageApiFactory(RecordingLoggerProvider logs) : WanetraApiFactory
    {
        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IOutageRepository>();
                services.AddSingleton<IOutageRepository, FailingOutageRepository>();
                services.AddSingleton<ILoggerProvider>(logs);
            });
        }
    }

    private sealed class FailingOutageRepository : IOutageRepository
    {
        public Task<Outage?> GetOpenOutageAsync(CancellationToken cancellationToken) => Task.FromResult<Outage?>(null);

        public Task<IReadOnlyList<Outage>> GetRecentOutagesAsync(int count, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("outage repository unavailable");

        public Task<IReadOnlyList<Outage>> GetOutagesOverlappingAsync(
            DateTime from,
            DateTime to,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<Outage>>([]);

        public void AddOutage(Outage outage)
        {
        }

        public Task<int> DeleteOutagesOlderThanAsync(DateTime cutoff, CancellationToken cancellationToken) =>
            Task.FromResult(0);

        public Task SaveChangesAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    private sealed class RecordingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<LogEntry> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new RecordingLogger(Entries);

        public void Dispose()
        {
        }

        private sealed class RecordingLogger(ConcurrentQueue<LogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter) =>
                entries.Enqueue(new LogEntry(logLevel, formatter(state, exception), exception));
        }
    }

    private sealed record LogEntry(LogLevel Level, string Message, Exception? Exception);
}
