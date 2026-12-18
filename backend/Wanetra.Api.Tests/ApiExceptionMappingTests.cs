using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Wanetra.Api.Contracts;
using Wanetra.Api.Errors;
using Wanetra.Application.Auth;
using Wanetra.Application.Lan;
using Wanetra.Application.Notifications;
using Wanetra.Application.Probes;
using Wanetra.Application.Settings;
using Microsoft.Extensions.DependencyInjection;

namespace Wanetra.Api.Tests;

public class ApiExceptionMappingTests
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly ServiceProvider Services = new ServiceCollection()
        .AddLogging()
        .AddOptions()
        .BuildServiceProvider();

    [Fact]
    public async Task Maps_auth_exceptions()
    {
        (AuthErrorKind Kind, int Status, string Code)[] cases =
        [
            (AuthErrorKind.InvalidCredentials, StatusCodes.Status401Unauthorized, "invalid_credentials"),
            (AuthErrorKind.SetupNotAvailable, StatusCodes.Status409Conflict, "setup_not_available"),
            (AuthErrorKind.InvalidSetupCode, StatusCodes.Status403Forbidden, "invalid_setup_code"),
            (AuthErrorKind.Validation, StatusCodes.Status400BadRequest, "invalid_request"),
            (AuthErrorKind.EnvLocked, StatusCodes.Status409Conflict, "auth_locked"),
            (AuthErrorKind.AlreadyInState, StatusCodes.Status409Conflict, "auth_unchanged"),
            (AuthErrorKind.NoAccount, StatusCodes.Status409Conflict, "no_account"),
        ];

        foreach (var (kind, status, code) in cases)
        {
            var mapped = await MapAsync(new AuthException(kind, "auth failed"));

            Assert.True(mapped.Status == status, $"{kind}: expected {status}, got {mapped.Status}");
            Assert.Equal(code, mapped.Error?.Code);
            Assert.Equal("auth failed", mapped.Error?.Message);
        }
    }

    [Fact]
    public async Task Maps_throttled_auth_exception_with_retry_after()
    {
        var mapped = await MapAsync(new AuthException(AuthErrorKind.Throttled, "slow down", TimeSpan.FromSeconds(30)));

        Assert.Equal(StatusCodes.Status429TooManyRequests, mapped.Status);
        Assert.Equal("30", mapped.RetryAfter);
        Assert.Equal("too_many_attempts", mapped.Error?.Code);
    }

    [Fact]
    public async Task Maps_settings_exceptions()
    {
        (SettingsErrorKind Kind, int Status, string Code)[] cases =
        [
            (SettingsErrorKind.UnknownSetting, StatusCodes.Status400BadRequest, "unknown_setting"),
            (SettingsErrorKind.SettingLocked, StatusCodes.Status409Conflict, "setting_locked"),
            (SettingsErrorKind.InvalidSetting, StatusCodes.Status400BadRequest, "invalid_setting"),
        ];

        foreach (var (kind, status, code) in cases)
        {
            var mapped = await MapAsync(new SettingsException(kind, "key", "bad setting"));

            Assert.True(mapped.Status == status, $"{kind}: expected {status}, got {mapped.Status}");
            Assert.Equal(code, mapped.Error?.Code);
        }
    }

    [Fact]
    public async Task Maps_probe_target_exceptions()
    {
        (ProbeTargetErrorKind Kind, int Status, string Code)[] cases =
        [
            (ProbeTargetErrorKind.NotFound, StatusCodes.Status404NotFound, "probe_target_not_found"),
            (ProbeTargetErrorKind.Duplicate, StatusCodes.Status409Conflict, "probe_target_duplicate"),
            (ProbeTargetErrorKind.LimitReached, StatusCodes.Status409Conflict, "probe_target_limit"),
            (ProbeTargetErrorKind.Invalid, StatusCodes.Status400BadRequest, "invalid_request"),
        ];

        foreach (var (kind, status, code) in cases)
        {
            var mapped = await MapAsync(new ProbeTargetException(kind, "bad target"));

            Assert.True(mapped.Status == status, $"{kind}: expected {status}, got {mapped.Status}");
            Assert.Equal(code, mapped.Error?.Code);
        }
    }

    [Fact]
    public async Task Maps_device_exceptions()
    {
        var notFound = await MapAsync(new DeviceException(DeviceErrorKind.NotFound, "missing"));
        Assert.Equal(StatusCodes.Status404NotFound, notFound.Status);
        Assert.Equal("device_not_found", notFound.Error?.Code);

        var invalid = await MapAsync(new DeviceException(DeviceErrorKind.Invalid, "invalid"));
        Assert.Equal(StatusCodes.Status400BadRequest, invalid.Status);
        Assert.Equal("invalid_request", invalid.Error?.Code);
    }

    [Fact]
    public async Task Maps_series_and_argument_exceptions_to_invalid_request()
    {
        var series = await MapAsync(new SeriesException("bad series"));
        Assert.Equal(StatusCodes.Status400BadRequest, series.Status);
        Assert.Equal("invalid_request", series.Error?.Code);
        Assert.Equal("bad series", series.Error?.Message);

        var argument = await MapAsync(new ArgumentException("bad argument"));
        Assert.Equal(StatusCodes.Status400BadRequest, argument.Status);
        Assert.Equal("invalid_request", argument.Error?.Code);
        Assert.Equal("bad argument", argument.Error?.Message);

        var outOfRange = await MapAsync(new ArgumentOutOfRangeException("count", "count is out of range"));
        Assert.Equal(StatusCodes.Status400BadRequest, outOfRange.Status);
        Assert.Equal("invalid_request", outOfRange.Error?.Code);
    }

    [Fact]
    public async Task Maps_notification_delivery_exception_to_bad_gateway()
    {
        var mapped = await MapAsync(new NotificationDeliveryException("delivery failed", new InvalidOperationException()));

        Assert.Equal(StatusCodes.Status502BadGateway, mapped.Status);
        Assert.Equal("notification_failed", mapped.Error?.Code);
        Assert.Equal("Test notification failed.", mapped.Error?.Message);
    }

    [Fact]
    public void Leaves_unexpected_exceptions_unmapped()
    {
        Assert.False(ApiExceptionMapping.TryMap(new InvalidOperationException("boom"), out _));
    }

    private static async Task<MappedResult> MapAsync(Exception exception)
    {
        Assert.True(ApiExceptionMapping.TryMap(exception, out var result));

        var context = new DefaultHttpContext { RequestServices = Services };
        context.Response.Body = new MemoryStream();
        await result.ExecuteAsync(context);
        context.Response.Body.Position = 0;

        var error = await JsonSerializer.DeserializeAsync<ApiError>(context.Response.Body, JsonOptions);

        return new MappedResult(
            context.Response.StatusCode,
            error,
            context.Response.Headers.RetryAfter.ToString());
    }

    private sealed record MappedResult(int Status, ApiError? Error, string RetryAfter);
}
