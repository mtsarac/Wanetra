using Wanetra.Api.Contracts;
using Wanetra.Api.Errors;
using Wanetra.Application.Notifications;

namespace Wanetra.Api.Endpoints;

public static class NotificationEndpoints
{
    public static IEndpointRouteBuilder MapNotificationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var notifications = endpoints.MapGroup("/api/notifications");

        notifications.MapGet("", async (
            NotificationConfigurationService service,
            CancellationToken cancellationToken) =>
        {
            var configurations = await service.ListAsync(cancellationToken);
            return Results.Ok(NotificationConfigurationListResponse.From(configurations));
        }).Produces<NotificationConfigurationListResponse>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError);

        notifications.MapPut("", async (
            NotificationConfigurationUpdateListRequest request,
            NotificationConfigurationService service,
            CancellationToken cancellationToken) =>
        {
            var saved = await service.SaveAsync(
                request.Configurations
                    .Select(configuration => (configuration.Provider, configuration.Enabled, configuration.ConfigurationJson))
                    .ToList(),
                cancellationToken);

            return Results.Ok(NotificationConfigurationListResponse.From(saved));
        }).Produces<NotificationConfigurationListResponse>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status400BadRequest)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError)
            .AddEndpointFilter<ApiExceptionFilter>();

        notifications.MapPost("/test", async (
            NotificationTestRequest request,
            NotificationConfigurationService service,
            NotificationDispatcher dispatcher,
            CancellationToken cancellationToken) =>
        {
            string provider;
            string configurationJson;
            if (request.Id.HasValue)
            {
                var stored = (await service.ListAsync(cancellationToken))
                    .FirstOrDefault(configuration => configuration.Id == request.Id.Value);
                if (stored is null)
                {
                    return Results.NotFound();
                }

                if (stored.SecretsUnreadable)
                {
                    return Results.BadRequest(new ApiError(
                        "secrets_unreadable",
                        "Stored notification secrets cannot be decrypted. Enter them again."));
                }

                provider = stored.Provider;
                configurationJson = stored.ConfigurationJson;
            }
            else if (request.Provider is not null && request.ConfigurationJson is not null)
            {
                provider = request.Provider;
                configurationJson = request.ConfigurationJson;
            }
            else
            {
                return Results.BadRequest(new ApiError("invalid_request", "Provide id or provider with configurationJson."));
            }

            await dispatcher.SendTestAsync(provider, configurationJson, cancellationToken);

            return Results.Ok();
        }).Produces(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status400BadRequest)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces(StatusCodes.Status404NotFound)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError)
            .Produces<ApiError>(StatusCodes.Status502BadGateway)
            .AddEndpointFilter<ApiExceptionFilter>();

        return endpoints;
    }
}
