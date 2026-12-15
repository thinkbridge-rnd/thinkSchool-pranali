using FluentAssertions;
using QuotesApi.Models;

namespace Quotes.Tests.Unit.Models;

public class QuoteTests
{
    [Fact]
    public void Create_ValidInput_ReturnsSuccessWithTrimmedValues()
    {
        // Arrange
        var author = "  Bob  ";
        var text = "  Hello there  ";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Errors.Should().BeEmpty();
        result.Quote!.Author.Should().Be("Bob");
        result.Quote.Text.Should().Be("Hello there");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("a")]
    public void Create_AuthorBlankOrTooShort_ReturnsAuthorError(string? author)
    {
        // Arrange
        var text = "Valid text";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().ContainSingle()
            .Which.Field.Should().Be("author");
    }

    [Theory]
    [InlineData(101)]
    [InlineData(500)]
    public void Create_AuthorTooLong_ReturnsAuthorError(int length)
    {
        // Arrange
        var author = new string('a', length);
        var text = "Valid text";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().ContainSingle()
            .Which.Field.Should().Be("author");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(100)]
    public void Create_AuthorAtLimits_ReturnsSuccess(int length)
    {
        // Arrange
        var author = new string('a', length);
        var text = "Valid text";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("ab")]
    public void Create_TextBlankOrTooShort_ReturnsTextError(string? text)
    {
        // Arrange
        var author = "Bob";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().ContainSingle()
            .Which.Field.Should().Be("text");
    }

    [Fact]
    public void Create_TextTooLong_ReturnsTextError()
    {
        // Arrange
        var author = "Bob";
        var text = new string('t', 1001);

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().ContainSingle()
            .Which.Field.Should().Be("text");
    }

    [Theory]
    [InlineData(3)]
    [InlineData(1000)]
    public void Create_TextAtLimits_ReturnsSuccess(int length)
    {
        // Arrange
        var author = "Bob";
        var text = new string('t', length);

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeTrue();
    }

    [Fact]
    public void Create_AuthorTooShortAfterTrimming_ReturnsAuthorError()
    {
        // Arrange
        var author = " a ";
        var text = "Valid text";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().ContainSingle()
            .Which.Field.Should().Be("author");
    }

    [Fact]
    public void Create_TextTooShortAfterTrimming_ReturnsTextError()
    {
        // Arrange
        var author = "Valid Author";
        var text = "  ab  ";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().ContainSingle()
            .Which.Field.Should().Be("text");
    }

    [Fact]
    public void Create_AuthorAtMaxLengthWithSurroundingSpaces_ReturnsSuccessWithTrimmedAuthor()
    {
        // Arrange
        var trimmedAuthor = new string('a', Quote.MaxAuthorLength);
        var author = $"  {trimmedAuthor}  ";
        var text = "Valid text";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeTrue();
        result.Errors.Should().BeEmpty();
        result.Quote!.Author.Should().Be(trimmedAuthor);
    }

    [Fact]
    public void Create_AuthorAndTextInvalid_ReturnsBothErrors()
    {
        // Arrange
        var author = "a";
        var text = "ab";

        // Act
        var result = Quote.Create(author, text);

        // Assert
        result.IsSuccess.Should().BeFalse();
        result.Errors.Select(error => error.Field)
            .Should().BeEquivalentTo(["author", "text"]);
    }
}
