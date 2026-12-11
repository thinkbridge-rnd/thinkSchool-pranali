using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace Quotes.Tests.Integration.Support;

// Test-only: records the real HttpContext.TraceIdentifier of every request on the server side,
// so tests can compare it with the TraceId in the logs without the API returning it in a header.
// A startup filter runs its middleware before the app's own pipeline; the app code is unchanged.
public sealed class TraceIdentifierRecorder : IStartupFilter
{
    private readonly ConcurrentQueue<(string Path, string TraceIdentifier)> _requests = new();

    public IReadOnlyList<(string Path, string TraceIdentifier)> Requests => _requests.ToArray();

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, nextMiddleware) =>
        {
            _requests.Enqueue((context.Request.Path.Value ?? string.Empty, context.TraceIdentifier));
            await nextMiddleware(context);
        });

        next(app);
    };
}
