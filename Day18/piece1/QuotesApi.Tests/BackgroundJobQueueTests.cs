using QuotesApi.BackgroundJobs;

namespace QuotesApi.Tests;

public sealed class BackgroundJobQueueTests
{
    [Fact]
    public void A_full_queue_refuses_more_jobs()
    {
        var queue = new BackgroundJobQueue();
        for (var id = 1; id <= BackgroundJobQueue.Capacity; id++)
            Assert.True(queue.TryEnqueue(new QuoteCreatedJob(id)));

        var accepted = queue.TryEnqueue(new QuoteCreatedJob(101));

        Assert.False(accepted);
        Assert.Equal(BackgroundJobQueue.Capacity, queue.Count);
    }
}
