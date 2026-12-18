namespace Wanetra.Api.Errors;

public sealed class ApiExceptionFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        try
        {
            return await next(context);
        }
        catch (Exception exception)
        {
            if (ApiExceptionMapping.TryMap(exception, out var result))
            {
                return result;
            }

            throw;
        }
    }
}
