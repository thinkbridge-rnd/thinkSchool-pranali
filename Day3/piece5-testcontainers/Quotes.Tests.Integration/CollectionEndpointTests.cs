using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Quotes.Tests.Integration.Support;

namespace Quotes.Tests.Integration;

[Collection(SqlServerCollection.Name)]
public class CollectionEndpointTests
{
    private readonly SqlServerFixture _sql;

    public CollectionEndpointTests(SqlServerFixture sql) => _sql = sql;

    [Fact]
    public async Task CreateCollection_ValidOwner_Returns200()
    {
        // Arrange
        await using var factory = new QuotesApiFactory(_sql);
        var client = factory.CreateClient();
        var request = new { name = "Favourites", ownerId = 1 };

        // Act
        var response = await client.PostAsJsonAsync("/api/collections", request);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
