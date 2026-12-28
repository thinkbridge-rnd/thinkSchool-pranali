using System.Collections.Concurrent;
using QuotesApi.BackgroundJobs;
using QuotesApi.Models;
using QuotesApi.Repositories;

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

// Returns a quote for any ID, so the worker tests need no database.
internal sealed class FakeQuoteRepository : IQuoteRepository
{
    public Task<Quote?> GetByIdAsync(int id, CancellationToken cancellationToken) =>
        Task.FromResult<Quote?>(new Quote { Id = id, Author = "Test", Text = "Test quote" });

    public Task<List<Quote>> GetQuotesAsync(int page, int size, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<Quote> AddAsync(Quote quote, CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<bool> DeleteAsync(int id, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
