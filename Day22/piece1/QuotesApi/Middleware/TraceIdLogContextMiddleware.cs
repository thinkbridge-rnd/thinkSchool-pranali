using Serilog.Context;

namespace QuotesApi.Middleware;

// Adds the request's TraceIdentifier as a "TraceId" property to every log line written
// while this request is handled, so all lines of one request can be found together.
// Registered first in Program.cs, so it also covers ExceptionMiddleware and authentication.
public class TraceIdLogContextMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context)
    {
        // LogContext flows with async code, and the using block keeps the property
        // until the rest of the pipeline has finished.
        using (LogContext.PushProperty("TraceId", context.TraceIdentifier))
        {
            await next(context);
        }
    }
}
