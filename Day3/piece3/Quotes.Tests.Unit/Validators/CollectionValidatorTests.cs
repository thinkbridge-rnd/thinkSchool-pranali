using FluentAssertions;
using QuotesApi.DTOs;
using QuotesApi.Validators;

namespace Quotes.Tests.Unit.Validators;

public class CollectionValidatorTests
{
    [Fact]
    public void ValidateCreate_OwnerIdMissing_ReturnsOwnerIdError()
    {
        // Arrange
        var request = new CreateCollectionRequest("Favourites", null);

        // Act
        var errors = CollectionValidator.ValidateCreate(request);

        // Assert
        errors.Should().ContainKey("ownerId");
    }

    [Fact]
    public void ValidateCreate_OwnerIdPresent_ReturnsNoErrors()
    {
        // Arrange
        var request = new CreateCollectionRequest("Favourites", 7);

        // Act
        var errors = CollectionValidator.ValidateCreate(request);

        // Assert
        errors.Should().BeEmpty();
    }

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
