using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.OpenApi;
using Microsoft.AspNetCore.Diagnostics;
using Wanetra.Application.Startup;
using Wanetra.Application.Lan;
using Wanetra.Application.Probes;
using Wanetra.Application.SpeedTests;
using Wanetra.Api.Auth;
using Wanetra.Api.Secrets;
using Wanetra.Api.Endpoints;
using Prometheus;
using Wanetra.Api.Contracts;
using Wanetra.Api.Prometheus;
using Wanetra.Application;
using Wanetra.Infrastructure;
using Wanetra.Domain;
using Wanetra.Infrastructure.Persistence;
using Wanetra.Api.Logging;

const string allowedHostsKey = "AllowedHosts";
const string allowedHostsEnvironmentVariable = "WANETRA_ALLOWED_HOSTS";

static string StripPort(string host)
{
    var colon = host.LastIndexOf(':');
    if (colon <= 0)
    {
        return host;
    }

    var port = host[(colon + 1)..];
    if (port.Length == 0 || !port.All(char.IsAsciiDigit))
    {
        return host;
    }

    var name = host[..colon];
    return name.Contains(':') && !name.StartsWith('[') ? host : name;
}

var builder = WebApplication.CreateBuilder(args);
LoggingSetup.Configure(builder.Logging, builder.Configuration);
var extraAllowedHosts = builder.Configuration[allowedHostsEnvironmentVariable]
    ?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .Select(StripPort)
    .ToArray();
if (extraAllowedHosts is { Length: > 0 })
{
    var configuredHosts = builder.Configuration[allowedHostsKey];
    var hosts = string.Join(';', extraAllowedHosts);
    builder.Configuration[allowedHostsKey] = string.IsNullOrWhiteSpace(configuredHosts)
        ? hosts
        : $"{configuredHosts};{hosts}";
}

var dataPath = Path.GetFullPath(
    builder.Configuration["WANETRA_DATA_PATH"] ?? "/data",
    builder.Environment.ContentRootPath);
builder.Services.AddWanetraDataProtection(builder.Configuration, dataPath);
builder.Services.AddSingleton<WanetraMetrics>();
builder.Services.AddSingleton<ISpeedTestMetrics>(services => services.GetRequiredService<WanetraMetrics>());
builder.Services.AddSingleton<IProbeMetrics>(services => services.GetRequiredService<WanetraMetrics>());
builder.Services.AddSingleton<ILanMetrics>(services => services.GetRequiredService<WanetraMetrics>());
builder.Services.AddApplication();
builder.Services.AddInfrastructure(dataPath);

builder.Services.AddHealthChecks()
    .AddDbContextCheck<WanetraDbContext>("database", tags: ["ready"]);
builder.Services.AddOpenApi(options =>
{
    options.AddSchemaTransformer((schema, context, _) =>
    {
        if (context.JsonTypeInfo.Type == typeof(string) && schema.Type is null)
        {
            schema.Type = context.JsonPropertyInfo is { IsGetNullable: true }
                ? JsonSchemaType.String | JsonSchemaType.Null
                : JsonSchemaType.String;
        }

        if (context.JsonPropertyInfo is null
            && context.JsonTypeInfo.Type == typeof(NotificationConfigurationUpdateRequest))
        {
            schema.Description =
                "Updates one notification channel. Blank or omitted secret fields (ntfy password and token, webhook headers) keep the stored value byte-for-byte; an explicit nonblank value replaces it, and webhook headers are replaced as a whole object, so submit every header you want to keep.";
        }

        if (context.ParameterDescription is null
            && schema.Type is { } type
            && (type & (JsonSchemaType.Integer | JsonSchemaType.Number)) != 0
            && (type & JsonSchemaType.String) != 0)
        {
            schema.Type = type & ~JsonSchemaType.String;
            schema.Pattern = null;
        }

        return Task.CompletedTask;
    });
    options.AddDocumentTransformer((document, _, _) =>
    {
        foreach (var (path, pathItem) in document.Paths ?? [])
        {
            foreach (var (method, operation) in pathItem.Operations ?? [])
            {
                if (operation.Responses is not { } responses)
                {
                    continue;
                }

                var isMutation = path.StartsWith("/api", StringComparison.Ordinal)
                    && !HttpMethods.IsGet(method.Method)
                    && !HttpMethods.IsHead(method.Method)
                    && !HttpMethods.IsOptions(method.Method);
                if (isMutation)
                {
                    operation.Parameters ??= [];
                    if (!operation.Parameters.Any(parameter =>
                        string.Equals(parameter.Name, AuthMiddleware.CsrfHeader, StringComparison.OrdinalIgnoreCase)))
                    {
                        operation.Parameters.Add(new OpenApiParameter
                        {
                            Name = AuthMiddleware.CsrfHeader,
                            In = ParameterLocation.Header,
                            Required = true,
                            Schema = new OpenApiSchema { Type = JsonSchemaType.String },
                        });
                    }

                    if (!responses.ContainsKey("403"))
                    {
                        responses["403"] = new OpenApiResponse
                        {
                            Description = "Forbidden. State-changing requests must send the X-Wanetra-Request header.",
                            Content = new Dictionary<string, OpenApiMediaType>
                            {
                                ["application/json"] = new OpenApiMediaType
                                {
                                    Schema = new OpenApiSchemaReference("ApiError", document),
                                },
                            },
                        };
                    }
                }

                var hasRequestBody = operation.RequestBody is not null;
                if (hasRequestBody && !responses.ContainsKey("415"))
                {
                    responses["415"] = new OpenApiResponse
                    {
                        Description = "Unsupported Media Type. Send the body as application/json.",
                    };
                }

                if (!hasRequestBody && (operation.Parameters?.Count ?? 0) == 0)
                {
                    continue;
                }

                if (!responses.TryGetValue("400", out var badRequest))
                {
                    responses["400"] = new OpenApiResponse
                    {
                        Description = "Bad Request. The body is empty when the request cannot be bound.",
                    };
                }
                else if (badRequest is OpenApiResponse { Content.Count: > 0 } response)
                {
                    response.Description =
                        "Bad Request. An empty body means the request could not be bound; otherwise the body is an ApiError.";
                }
            }
        }

        return Task.CompletedTask;
    });
});

var app = builder.Build();
app.Use(async (context, next) =>
{
    var requestId = context.TraceIdentifier;
    context.Response.OnStarting(() =>
    {
        context.Response.Headers[ApiHeaders.RequestId] = requestId;
        return Task.CompletedTask;
    });
    await next(context);
});
app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var exception = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    var requestId = context.TraceIdentifier;
    context.RequestServices.GetRequiredService<ILogger<Program>>()
        .LogError(exception, "Unhandled exception for request {RequestId}", requestId);
    context.Response.StatusCode = StatusCodes.Status500InternalServerError;

    await context.Response.WriteAsJsonAsync(new ApiError("internal_error", "An unexpected error occurred."));
}));

await app.Services.InitializeDatabaseAsync();
await app.Services.MigrateNotificationSecretsAsync();
await app.Services.GetRequiredService<StartupInitializer>().InitializeAsync(CancellationToken.None);

app.UseHttpMetrics();
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseMiddleware<AuthMiddleware>();

app.MapHealthChecks("/health", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains("ready") });
app.MapOpenApi();
app.MapAuthEndpoints();
app.MapSettingsEndpoints();
app.MapWanetraMetrics("/metrics", app.Services.GetRequiredService<WanetraMetrics>().Registry);
app.MapSpeedTestEndpoints();
app.MapScheduleEndpoints();
app.MapBaselineEndpoints();
app.MapAlertEndpoints();
app.MapProbeEndpoints();
app.MapLanEndpoints();
app.MapNotificationEndpoints();
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
