using Wanetra.Api.Contracts;
using Wanetra.Api.Errors;
using Wanetra.Application.Scheduling;

namespace Wanetra.Api.Endpoints;

public static class ScheduleEndpoints
{
    private const int DefaultNextRuns = 5;

    public static IEndpointRouteBuilder MapScheduleEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var schedule = endpoints.MapGroup("/api/schedule");

        schedule.MapGet("", Get).AddEndpointFilter<ApiExceptionFilter>()
            .Produces<ScheduleResponse>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status400BadRequest)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError);
        schedule.MapPut("", Update).AddEndpointFilter<ApiExceptionFilter>()
            .Produces<ScheduleResponse>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status400BadRequest)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError);
        schedule.MapGet("/next-runs", GetNextRuns).AddEndpointFilter<ApiExceptionFilter>()
            .Produces<ScheduleNextRunsResponse>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status400BadRequest)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError);

        return endpoints;
    }

    private static async Task<IResult> Get(
        ScheduleService service,
        CancellationToken cancellationToken)
    {
        var settings = await service.GetAsync(cancellationToken);
        var runs = await service.GetNextRunsAsync(DefaultNextRuns, cancellationToken);

        return Results.Ok(ScheduleResponse.From(settings, runs));
    }

    private static async Task<IResult> Update(
        ScheduleUpdateRequest request,
        ScheduleService service,
        CancellationToken cancellationToken)
    {
        var settings = await service.UpdateAsync(
            request.Enabled,
            request.CronExpression,
            request.Timezone,
            cancellationToken);
        var runs = await service.GetNextRunsAsync(DefaultNextRuns, cancellationToken);

        return Results.Ok(ScheduleResponse.From(settings, runs));
    }

    private static async Task<IResult> GetNextRuns(
        ScheduleService service,
        CancellationToken cancellationToken,
        int count = DefaultNextRuns)
    {
        if (count is < 1 or > ScheduleCalculator.MaxNextRuns)
        {
            return Invalid($"count must be between 1 and {ScheduleCalculator.MaxNextRuns}.");
        }

        var runs = await service.GetNextRunsAsync(count, cancellationToken);

        return Results.Ok(new ScheduleNextRunsResponse(runs));
    }

    private static IResult Invalid(string message) =>
        Results.BadRequest(new ApiError("invalid_request", message));
}
