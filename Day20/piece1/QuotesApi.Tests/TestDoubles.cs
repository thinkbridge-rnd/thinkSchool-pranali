using System.Collections.Concurrent;
using QuotesApi.BackgroundJobs;
using QuotesApi.Messaging;
using QuotesApi.Models;

namespace QuotesApi.Tests;

internal static class Wait
{
    // Only a safety net: a broken test fails after this long instead of hanging the run.
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);

    public static TaskCompletionSource Signal() =>
        new(TaskCreationOptions.RunContinuationsAsynchronously);
}

// A sender whose behaviour each test chooses. It records what the worker did with it.
internal sealed class FakeSender(Func<Quote, CancellationToken, Task>? send = null)
    : IQuoteNotificationSender
{
    private readonly ConcurrentQueue<int> _started = new();
    private readonly ConcurrentQueue<int> _sent = new();

    // Completes when the first job reaches the sender.
    public TaskCompletionSource FirstStarted { get; } = Wait.Signal();

    // Completes when the job for this quote ID has been sent.
    public int SignalOnSentId { get; init; }
    public TaskCompletionSource Signalled { get; } = Wait.Signal();

    public int[] Started => [.. _started];
    public int[] Sent => [.. _sent];

    public async Task SendQuoteCreatedAsync(Quote quote, CancellationToken cancellationToken)
    {
        _started.Enqueue(quote.Id);
        FirstStarted.TrySetResult();

        if (send is not null)
            await send(quote, cancellationToken);

        _sent.Enqueue(quote.Id);
        if (quote.Id == SignalOnSentId)
            Signalled.TrySetResult();
    }
}

// Records the events instead of sending them to Azure. Each test chooses what publishing does.
internal sealed class FakePublisher(Func<QuoteCreatedEvent, CancellationToken, Task>? publish = null)
    : IQuoteEventPublisher
{
    private readonly ConcurrentQueue<QuoteCreatedEvent> _published = new();

    // Every publish attempt, including those that then fail.
    public QuoteCreatedEvent[] Published => [.. _published];

    public Task PublishQuoteCreatedAsync(
        QuoteCreatedEvent quoteCreated, CancellationToken cancellationToken)
    {
        _published.Enqueue(quoteCreated);
        return publish?.Invoke(quoteCreated, cancellationToken) ?? Task.CompletedTask;
    }
}
