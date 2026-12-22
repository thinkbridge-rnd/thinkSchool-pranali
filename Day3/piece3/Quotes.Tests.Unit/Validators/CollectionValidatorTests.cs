using FluentAssertions;
using QuotesApi.DTOs;
using QuotesApi.Validators;

namespace Quotes.Tests.Unit.Validators;

public class CollectionValidatorTests
{
    [Fact]
    public void ValidateAddItem_QuoteIdMissing_ReturnsQuoteIdError()
    {
        // Arrange
        var request = new AddCollectionItemRequest(null);

        // Act
        var errors = CollectionValidator.ValidateAddItem(request);

        // Assert
        errors.Should().ContainKey("quoteId");
    }

    [Fact]
    public void ValidateAddItem_QuoteIdPresent_ReturnsNoErrors()
    {
        // Arrange
        var request = new AddCollectionItemRequest(5);

        // Act
        var errors = CollectionValidator.ValidateAddItem(request);

        // Assert
        errors.Should().BeEmpty();
    }
}
