using Wanetra.Api.Contracts;
using Wanetra.Api.Errors;
using Wanetra.Application.Lan;
using Wanetra.Application.Settings;

namespace Wanetra.Api.Endpoints;

public static class LanEndpoints
{
    private const int DefaultEventCount = 50;
    private const int MaxEventCount = 200;

    public static IEndpointRouteBuilder MapLanEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/lan/status", async (DeviceService service, CancellationToken cancellationToken) =>
            Results.Ok(LanStatusResponse.From(await service.GetStatusAsync(cancellationToken))))
            .Produces<LanStatusResponse>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError);

        endpoints.MapPost("/api/lan/scan", (
            LanScanCoordinator coordinator,
            SettingsSnapshot settings,
            IHostApplicationLifetime lifetime) =>
        {
            if (!settings.GetBool(SettingKeys.LanEnabled))
            {
                return Results.Conflict(new ApiError("lan_disabled", "Network scanning is turned off. Turn it on under Settings → Network scanning."));
            }

            return coordinator.TryStart("manual", lifetime.ApplicationStopping) is null
                ? Results.Conflict(new ApiError("scan_in_progress", "A scan is already running."))
                : Results.Accepted(value: new LanScanResponse("started"));
        }).Produces<LanScanResponse>(StatusCodes.Status202Accepted)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces<ApiError>(StatusCodes.Status409Conflict)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/lan/events", async (int? count, DeviceService service, CancellationToken cancellationToken) =>
            Results.Ok((await service.GetEventsAsync(null, Clamp(count), cancellationToken)).Select(DeviceEventResponse.From).ToList()))
            .Produces<DeviceEventResponse[]>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError);

        var devices = endpoints.MapGroup("/api/devices");

        devices.MapGet("", async (DeviceService service, CancellationToken cancellationToken) =>
            Results.Ok((await service.ListAsync(cancellationToken)).Select(DeviceResponse.From).ToList()))
            .Produces<DeviceResponse[]>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError);

        devices.MapPost("/mark-all-known", async (DeviceService service, CancellationToken cancellationToken) =>
            Results.Ok(new MarkKnownResponse(await service.MarkAllKnownAsync(cancellationToken))))
            .Produces<MarkKnownResponse>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError);

        devices.MapGet("/{id:long}", async (long id, DeviceService service, CancellationToken cancellationToken) =>
            Results.Ok(DeviceResponse.From(await service.GetAsync(id, cancellationToken))))
            .AddEndpointFilter<ApiExceptionFilter>()
            .Produces<DeviceResponse>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status404NotFound)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError);

        devices.MapPut("/{id:long}", async (long id, DeviceUpdateRequest? request, DeviceService service, CancellationToken cancellationToken) =>
        {
            if (request is null)
            {
                return Results.BadRequest(new ApiError("invalid_request", "A request body is required."));
            }

            var current = await service.GetAsync(id, cancellationToken);
            var updated = await service.UpdateAsync(
                id,
                new DeviceUpdate(request.Name ?? current.Name, request.Known ?? current.Known, request.Watch ?? current.Watch),
                cancellationToken);
            return Results.Ok(DeviceResponse.From(updated));
        }).AddEndpointFilter<ApiExceptionFilter>()
            .Produces<DeviceResponse>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status400BadRequest)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces<ApiError>(StatusCodes.Status404NotFound)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError);

        devices.MapDelete("/{id:long}", async (long id, DeviceService service, CancellationToken cancellationToken) =>
        {
            await service.DeleteAsync(id, cancellationToken);
            return Results.NoContent();
        }).AddEndpointFilter<ApiExceptionFilter>()
            .Produces(StatusCodes.Status204NoContent)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces<ApiError>(StatusCodes.Status404NotFound)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError);

        devices.MapGet("/{id:long}/events", async (long id, int? count, DeviceService service, CancellationToken cancellationToken) =>
            Results.Ok((await service.GetEventsAsync(id, Clamp(count), cancellationToken)).Select(DeviceEventResponse.From).ToList()))
            .AddEndpointFilter<ApiExceptionFilter>()
            .Produces<DeviceEventResponse[]>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status404NotFound)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError);

        return endpoints;
    }

    private static int Clamp(int? count) => Math.Clamp(count ?? DefaultEventCount, 1, MaxEventCount);
}
