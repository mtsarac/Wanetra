using Wanetra.Api.Auth;
using Wanetra.Api.Contracts;
using Wanetra.Api.Errors;
using Wanetra.Application.Auth;

namespace Wanetra.Api.Endpoints;

public static class AuthEndpoints
{
    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/auth");

        group.MapGet("/status", async (HttpContext context, AuthService auth, CancellationToken cancellationToken) =>
            Results.Ok(AuthStatusResponse.From(await auth.GetStatusAsync(SessionCookie.Read(context), cancellationToken))))
            .Produces<AuthStatusResponse>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError);

        group.MapPost("/setup", async (SetupRequest? request, HttpContext context, AuthService auth, CancellationToken cancellationToken) =>
        {
            var grant = await auth.SetupAsync(
                request?.SetupCode, request?.Username, request?.Password, ThrottleKey(context), cancellationToken);
            SessionCookie.Write(context, grant);
            return Results.Ok(AuthStatusResponse.From(await auth.GetStatusAsync(grant.Token, cancellationToken)));
        }).Produces<AuthStatusResponse>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status400BadRequest)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces<ApiError>(StatusCodes.Status409Conflict)
            .Produces<ApiError>(StatusCodes.Status429TooManyRequests)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError)
            .AddEndpointFilter<ApiExceptionFilter>();

        group.MapPost("/login", async (LoginRequest? request, HttpContext context, AuthService auth, CancellationToken cancellationToken) =>
        {
            var grant = await auth.LoginAsync(request?.Username, request?.Password, ThrottleKey(context), cancellationToken);
            SessionCookie.Write(context, grant);
            return Results.Ok(AuthStatusResponse.From(await auth.GetStatusAsync(grant.Token, cancellationToken)));
        }).Produces<AuthStatusResponse>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status400BadRequest)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces<ApiError>(StatusCodes.Status429TooManyRequests)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError)
            .AddEndpointFilter<ApiExceptionFilter>();

        group.MapPost("/logout", async (HttpContext context, AuthService auth, CancellationToken cancellationToken) =>
        {
            await auth.LogoutAsync(SessionCookie.Read(context), cancellationToken);
            SessionCookie.Clear(context);
            return Results.NoContent();
        }).Produces(StatusCodes.Status204NoContent)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError);

        group.MapPost("/change-password", async (ChangePasswordRequest? request, HttpContext context, AuthService auth, CancellationToken cancellationToken) =>
        {
            await auth.ChangePasswordAsync(
                SessionCookie.Read(context), request?.CurrentPassword, request?.NewPassword, ThrottleKey(context), cancellationToken);
            return Results.NoContent();
        }).Produces(StatusCodes.Status204NoContent)
            .Produces<ApiError>(StatusCodes.Status400BadRequest)
            .Produces<ApiError>(StatusCodes.Status409Conflict)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces<ApiError>(StatusCodes.Status429TooManyRequests)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError)
            .AddEndpointFilter<ApiExceptionFilter>();

        group.MapPost("/disable", async (DisableAuthRequest? request, HttpContext context, AuthService auth, CancellationToken cancellationToken) =>
        {
            await auth.DisableAsync(request?.Password, ThrottleKey(context), cancellationToken);
            SessionCookie.Clear(context);
            return Results.NoContent();
        }).Produces(StatusCodes.Status204NoContent)
            .Produces<ApiError>(StatusCodes.Status400BadRequest)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces<ApiError>(StatusCodes.Status409Conflict)
            .Produces<ApiError>(StatusCodes.Status429TooManyRequests)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError)
            .AddEndpointFilter<ApiExceptionFilter>();

        group.MapPost("/enable", async (AuthService auth, CancellationToken cancellationToken) =>
        {
            await auth.EnableAsync(cancellationToken);
            return Results.NoContent();
        }).Produces(StatusCodes.Status204NoContent)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces<ApiError>(StatusCodes.Status409Conflict)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError)
            .AddEndpointFilter<ApiExceptionFilter>();

        group.MapPost("/metrics-token", async (AuthService auth, CancellationToken cancellationToken) =>
            Results.Ok(new MetricsTokenResponse(await auth.RotateMetricsTokenAsync(cancellationToken))))
            .Produces<MetricsTokenResponse>(StatusCodes.Status200OK)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces<ApiError>(StatusCodes.Status409Conflict)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError)
            .AddEndpointFilter<ApiExceptionFilter>();

        group.MapDelete("/metrics-token", async (AuthService auth, CancellationToken cancellationToken) =>
        {
            await auth.RevokeMetricsTokenAsync(cancellationToken);
            return Results.NoContent();
        }).Produces(StatusCodes.Status204NoContent)
            .Produces<ApiError>(StatusCodes.Status401Unauthorized)
            .Produces<ApiError>(StatusCodes.Status403Forbidden)
            .Produces<ApiError>(StatusCodes.Status409Conflict)
            .Produces<ApiError>(StatusCodes.Status500InternalServerError)
            .AddEndpointFilter<ApiExceptionFilter>();

        return endpoints;
    }

    private static string ThrottleKey(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
