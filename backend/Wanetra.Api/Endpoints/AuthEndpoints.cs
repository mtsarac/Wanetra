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
            Results.Ok(AuthStatusResponse.From(await auth.GetStatusAsync(SessionCookie.Read(context), cancellationToken))));

        group.MapPost("/setup", async (SetupRequest? request, HttpContext context, AuthService auth, CancellationToken cancellationToken) =>
        {
            var grant = await auth.SetupAsync(
                request?.SetupCode, request?.Username, request?.Password, ThrottleKey(context), cancellationToken);
            SessionCookie.Write(context, grant);
            return Results.Ok(AuthStatusResponse.From(await auth.GetStatusAsync(grant.Token, cancellationToken)));
        }).AddEndpointFilter<ApiExceptionFilter>();

        group.MapPost("/login", async (LoginRequest? request, HttpContext context, AuthService auth, CancellationToken cancellationToken) =>
        {
            var grant = await auth.LoginAsync(request?.Username, request?.Password, ThrottleKey(context), cancellationToken);
            SessionCookie.Write(context, grant);
            return Results.Ok(AuthStatusResponse.From(await auth.GetStatusAsync(grant.Token, cancellationToken)));
        }).AddEndpointFilter<ApiExceptionFilter>();

        group.MapPost("/logout", async (HttpContext context, AuthService auth, CancellationToken cancellationToken) =>
        {
            await auth.LogoutAsync(SessionCookie.Read(context), cancellationToken);
            SessionCookie.Clear(context);
            return Results.NoContent();
        });

        group.MapPost("/change-password", async (ChangePasswordRequest? request, HttpContext context, AuthService auth, CancellationToken cancellationToken) =>
        {
            await auth.ChangePasswordAsync(
                SessionCookie.Read(context), request?.CurrentPassword, request?.NewPassword, ThrottleKey(context), cancellationToken);
            return Results.NoContent();
        }).AddEndpointFilter<ApiExceptionFilter>();

        group.MapPost("/disable", async (DisableAuthRequest? request, HttpContext context, AuthService auth, CancellationToken cancellationToken) =>
        {
            await auth.DisableAsync(request?.Password, ThrottleKey(context), cancellationToken);
            SessionCookie.Clear(context);
            return Results.NoContent();
        }).AddEndpointFilter<ApiExceptionFilter>();

        group.MapPost("/enable", async (AuthService auth, CancellationToken cancellationToken) =>
        {
            await auth.EnableAsync(cancellationToken);
            return Results.NoContent();
        }).AddEndpointFilter<ApiExceptionFilter>();

        group.MapPost("/metrics-token", async (AuthService auth, CancellationToken cancellationToken) =>
            Results.Ok(new MetricsTokenResponse(await auth.RotateMetricsTokenAsync(cancellationToken))))
            .AddEndpointFilter<ApiExceptionFilter>();

        group.MapDelete("/metrics-token", async (AuthService auth, CancellationToken cancellationToken) =>
        {
            await auth.RevokeMetricsTokenAsync(cancellationToken);
            return Results.NoContent();
        }).AddEndpointFilter<ApiExceptionFilter>();

        return endpoints;
    }

    private static string ThrottleKey(HttpContext context) =>
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
}
