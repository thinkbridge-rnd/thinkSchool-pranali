using Microsoft.AspNetCore.Mvc;

namespace QuotesApi.Middleware;

// Catches errors from any endpoint: bad input -> 400, anything else -> 500.
public class ExceptionMiddleware(
    RequestDelegate next,
    ILogger<ExceptionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (BadHttpRequestException exception) when (!context.Response.HasStarted)
        {
            // Malformed JSON or a missing required value is a client mistake,
            // so return its status code (400) instead of a 500.
            logger.LogWarning(
                exception,
                "Bad request while processing {Path}",
                context.Request.Path);

            await WriteProblemAsync(
                context,
                exception.StatusCode,
                "The request is invalid.",
                exception.Message);
        }
        catch (Exception exception)
        {
            logger.LogError(
                exception,
                "An unexpected error occurred while processing {Path}",
                context.Request.Path);

            if (context.Response.HasStarted)
                throw;

            await WriteProblemAsync(
                context,
                StatusCodes.Status500InternalServerError,
                "An unexpected error occurred.",
                "The server encountered an internal error.");
        }
    }

    private static async Task WriteProblemAsync(
        HttpContext context, int statusCode, string title, string detail)
    {
        context.Response.Clear();

        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Instance = context.Request.Path
        };

        context.Response.StatusCode = statusCode;

        await context.Response.WriteAsJsonAsync(
            problem, options: null, contentType: "application/problem+json");
    }
}
