using System.Text.Json;

public class ExceptionHandlingMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task Invoke(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (CustomException ex)
        {
            context.Response.StatusCode = 400;
            context.Response.ContentType = "application/json";

            var result = JsonSerializer.Serialize(new
            {
                errorCode = (int)ex.Code,
                error = ex.Code.ToString(),
                message = ex.Message
            });

            await context.Response.WriteAsync(result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception");

            context.Response.StatusCode = 500;
            context.Response.ContentType = "application/json";

            var result = JsonSerializer.Serialize(new
            {
                errorCode = 5000,
                error = "InternalServerError",
                message = "Unexpected error occurred"
            });

            await context.Response.WriteAsync(result);
        }
    }
}