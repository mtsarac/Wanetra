using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Wanetra.Api.Contracts;
using Wanetra.Application.Auth;
using Wanetra.Application.Lan;
using Wanetra.Application.Notifications;
using Wanetra.Application.Probes;
using Wanetra.Application.Settings;

namespace Wanetra.Api.Errors;

public static class ApiExceptionMapping
{
    public static bool TryMap(Exception exception, [NotNullWhen(true)] out IResult? result)
    {
        switch (exception)
        {
            case AuthException auth:
                result = MapAuth(auth);
                return true;
            case SettingsException settings:
                result = MapSettings(settings);
                return true;
            case ProbeTargetException probe:
                result = MapProbeTarget(probe);
                return true;
            case DeviceException device:
                result = MapDevice(device);
                return true;
            case SeriesException series:
                result = Invalid(series.Message);
                return true;
            case NotificationDeliveryException:
                result = Results.Json(
                    new ApiError("notification_failed", "Test notification failed."),
                    statusCode: StatusCodes.Status502BadGateway);
                return true;
            case ArgumentOutOfRangeException outOfRange:
                result = Invalid(outOfRange.Message);
                return true;
            case ArgumentException argument:
                result = Invalid(argument.Message);
                return true;
            default:
                result = null;
                return false;
        }
    }

    private static IResult MapAuth(AuthException exception) => exception.Kind switch
    {
        AuthErrorKind.InvalidCredentials => Results.Json(
            new ApiError("invalid_credentials", exception.Message), statusCode: StatusCodes.Status401Unauthorized),
        AuthErrorKind.Throttled => new ThrottledResult(exception),
        AuthErrorKind.SetupNotAvailable => Results.Conflict(new ApiError("setup_not_available", exception.Message)),
        AuthErrorKind.InvalidSetupCode => Results.Json(
            new ApiError("invalid_setup_code", exception.Message), statusCode: StatusCodes.Status403Forbidden),
        AuthErrorKind.Validation => Invalid(exception.Message),
        AuthErrorKind.EnvLocked => Results.Conflict(new ApiError("auth_locked", exception.Message)),
        AuthErrorKind.AlreadyInState => Results.Conflict(new ApiError("auth_unchanged", exception.Message)),
        AuthErrorKind.NoAccount => Results.Conflict(new ApiError("no_account", exception.Message)),
        _ => Results.Problem(),
    };

    private static IResult MapSettings(SettingsException exception) => exception.Kind switch
    {
        SettingsErrorKind.UnknownSetting => Invalid("unknown_setting", exception.Message),
        SettingsErrorKind.SettingLocked => Results.Conflict(new ApiError("setting_locked", exception.Message)),
        _ => Invalid("invalid_setting", exception.Message),
    };

    private static IResult MapProbeTarget(ProbeTargetException exception) => exception.Kind switch
    {
        ProbeTargetErrorKind.NotFound => Results.NotFound(new ApiError("probe_target_not_found", exception.Message)),
        ProbeTargetErrorKind.Duplicate => Results.Conflict(new ApiError("probe_target_duplicate", exception.Message)),
        ProbeTargetErrorKind.LimitReached => Results.Conflict(new ApiError("probe_target_limit", exception.Message)),
        _ => Invalid(exception.Message),
    };

    private static IResult MapDevice(DeviceException exception) => exception.Kind == DeviceErrorKind.NotFound
        ? Results.NotFound(new ApiError("device_not_found", exception.Message))
        : Invalid(exception.Message);

    private static IResult Invalid(string message) => Invalid("invalid_request", message);

    private static IResult Invalid(string code, string message) =>
        Results.BadRequest(new ApiError(code, message));

    private sealed class ThrottledResult(AuthException exception) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            var seconds = (int)Math.Ceiling((exception.RetryAfter ?? TimeSpan.FromMinutes(1)).TotalSeconds);
            httpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            httpContext.Response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
            await httpContext.Response.WriteAsJsonAsync(new ApiError("too_many_attempts", exception.Message));
        }
    }
}
