using FluentAssertions;
using QuotesApi.Models;

namespace Tests.Domain;

public class QuoteTests
{
    private const string ValidAuthor = "Ada";
    private const string ValidText = "Hello";

    private static string Chars(int count) => new('a', count);

    [Fact]
    public void ValidAuthorAndTextCreateQuote()
    {
        var result = Quote.Create(ValidAuthor, ValidText);

        result.IsSuccess.Should().BeTrue();
        result.Errors.Should().BeEmpty();
        result.Quote!.Author.Should().Be(ValidAuthor);
        result.Quote.Text.Should().Be(ValidText);
        result.Quote.IsDeleted.Should().BeFalse();
    }

    [Fact]
    public void AuthorAndTextAreTrimmed()
    {
        var result = Quote.Create("  Ada  ", "\tHello\n");

        result.IsSuccess.Should().BeTrue();
        result.Quote!.Author.Should().Be("Ada");
        result.Quote.Text.Should().Be("Hello");
    }

    [Fact]
    public void SpacesInsideAuthorAreKept()
    {
        var result = Quote.Create("Ada  Lovelace", ValidText);

        result.Quote!.Author.Should().Be("Ada  Lovelace");
    }

    [Theory]
    [InlineData(1)]
    [InlineData(200)]
    public void AuthorAtLimitsIsAccepted(int length)
    {
        var result = Quote.Create(Chars(length), ValidText);

        result.IsSuccess.Should().BeTrue();
        result.Quote!.Author.Should().HaveLength(length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public void BlankAuthorReturnsAuthorError(string? author)
    {
        var result = Quote.Create(author, ValidText);

        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().ContainSingle()
            .Which.Field.Should().Be("author");
    }

    [Fact]
    public void AuthorLongerThan200ReturnsAuthorError()
    {
        var result = Quote.Create(Chars(201), ValidText);

        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().ContainSingle()
            .Which.Field.Should().Be("author");
    }

    [Fact]
    public void PaddedAuthorIsTrimmedBeforeLengthCheck()
    {
        var result = Quote.Create("  " + Chars(200) + "  ", ValidText);

        result.IsSuccess.Should().BeTrue();
        result.Quote!.Author.Should().HaveLength(200);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1000)]
    public void TextAtLimitsIsAccepted(int length)
    {
        var result = Quote.Create(ValidAuthor, Chars(length));

        result.IsSuccess.Should().BeTrue();
        result.Quote!.Text.Should().HaveLength(length);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void BlankTextReturnsTextError(string? text)
    {
        var result = Quote.Create(ValidAuthor, text);

        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().ContainSingle()
            .Which.Field.Should().Be("text");
    }

    [Fact]
    public void TextLongerThan1000ReturnsTextError()
    {
        var result = Quote.Create(ValidAuthor, Chars(1001));

        result.IsSuccess.Should().BeFalse();
        result.Errors.Should().ContainSingle()
            .Which.Field.Should().Be("text");
    }

    [Fact]
    public void PaddedTextIsTrimmedBeforeLengthCheck()
    {
        var result = Quote.Create(ValidAuthor, "  " + Chars(1000) + "  ");

        result.IsSuccess.Should().BeTrue();
        result.Quote!.Text.Should().HaveLength(1000);
    }

    [Fact]
    public void InvalidAuthorAndTextReturnBothErrors()
    {
        var result = Quote.Create("", Chars(1001));

        result.IsSuccess.Should().BeFalse();
        result.Quote.Should().BeNull();
        result.Errors.Select(e => e.Field).Should().Equal("author", "text");
    }

    [Fact]
    public void ErrorMessagesStateTheLimits()
    {
        var result = Quote.Create(null, null);

        result.Errors.Select(e => e.Message).Should().Equal(
            "Author must contain 1-200 characters.",
            "Quote text must contain 1-1000 characters.");
    }

    [Fact]
    public void NewQuoteIsNotDeleted()
    {
        var quote = Quote.Create(ValidAuthor, ValidText).Quote!;

        quote.IsDeleted.Should().BeFalse();
    }

    [Fact]
    public void SoftDeleteMarksQuoteAsDeleted()
    {
        var quote = Quote.Create(ValidAuthor, ValidText).Quote!;

        quote.SoftDelete();

        quote.IsDeleted.Should().BeTrue();
    }

    [Fact]
    public void SoftDeletingTwiceKeepsQuoteDeleted()
    {
        var quote = Quote.Create(ValidAuthor, ValidText).Quote!;

        quote.SoftDelete();
        quote.SoftDelete();

        quote.IsDeleted.Should().BeTrue();
    }
}
