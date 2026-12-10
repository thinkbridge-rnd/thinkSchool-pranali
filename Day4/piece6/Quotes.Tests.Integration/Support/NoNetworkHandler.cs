namespace Quotes.Tests.Integration.Support;

// Used as the Entra scheme's HTTP handler in tests: any attempt to download keys or metadata fails the test.
public sealed class NoNetworkHandler : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken cancellationToken) =>
        throw new InvalidOperationException(
            $"Tests must not call external services, but a request was sent to {request.RequestUri}.");
}
