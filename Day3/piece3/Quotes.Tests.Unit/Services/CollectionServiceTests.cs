using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Quotes.Tests.Unit.Support;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;

namespace Quotes.Tests.Unit.Services;

public class CollectionServiceTests
{
    [Fact]
    public async Task AddItemAsync_ValidQuote_RecordsFakeClockTimeAsAddedAt()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
        var clock = new FakeClock(now);
        var collections = Substitute.For<ICollectionRepository>();
        var quotes = Substitute.For<IQuoteRepository>();
        var collection = new Collection("Favourites", 7);
        collections.GetByIdAsync(1, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Collection?>(collection));
        quotes.GetByIdAsync(5, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<Quote?>(new Quote { Id = 5, Author = "Bob", Text = "Hello" }));
        var service = new CollectionService(
            collections, quotes, clock, NullLogger<CollectionService>.Instance);

        // Act
        var result = await service.AddItemAsync(1, 5, CancellationToken.None);

        // Assert
        result.Collection.Should().NotBeNull();
        result.Collection!.Items.Single().AddedAt.Should().Be(now);
    }
}
