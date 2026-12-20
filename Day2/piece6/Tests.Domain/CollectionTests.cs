using FluentAssertions;
using QuotesApi.Models;

namespace Tests.Domain;

public class CollectionTests
{
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public void EmptyNameThrows(string name)
    {
        Action create = () => new Collection(name, 1);

        create.Should().Throw<ArgumentException>()
            .WithMessage("*required*");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(81)]
    public void NameWithWrongLengthThrows(int length)
    {
        var name = new string('a', length);
        Action create = () => new Collection(name, 1);

        create.Should().Throw<ArgumentException>()
            .WithMessage("*between 3 and 80*");
    }

    [Theory]
    [InlineData(3)]
    [InlineData(80)]
    public void NameWithBoundaryLengthIsAccepted(int length)
    {
        var name = new string('a', length);

        var collection = new Collection(name, 1);

        collection.Name.Should().Be(name);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void OwnerIdThatIsNotPositiveThrows(int ownerId)
    {
        Action create = () => new Collection("Favorites", ownerId);

        // The service uses ParamName to return an "ownerId" field error.
        create.Should().Throw<ArgumentException>()
            .WithMessage("*Owner ID must be positive*")
            .And.ParamName.Should().Be("ownerId");
    }

    [Fact]
    public void AddingThe51stItemThrowsAndKeeps50Items()
    {
        var collection = new Collection("Favorites", 1);
        foreach (var id in Enumerable.Range(1, 50))
            collection.AddItem(id, DateTimeOffset.UnixEpoch);
        Action add = () => collection.AddItem(51, DateTimeOffset.UnixEpoch);

        add.Should().Throw<InvalidOperationException>()
            .WithMessage("*more than 50*");
        collection.Items.Should().HaveCount(50);
    }

    [Fact]
    public void AddingDuplicateQuoteThrows()
    {
        var collection = new Collection("Favorites", 1);
        collection.AddItem(1, DateTimeOffset.UnixEpoch);
        Action add = () => collection.AddItem(1, DateTimeOffset.UnixEpoch);

        add.Should().Throw<InvalidOperationException>()
            .WithMessage("*already in this collection*");
    }

    [Fact]
    public void RemovingMissingQuoteThrows()
    {
        var collection = new Collection("Favorites", 1);
        Action remove = () => collection.RemoveItem(1);

        remove.Should().Throw<KeyNotFoundException>()
            .WithMessage("*not in this collection*");
    }

    [Fact]
    public void AddingThenRemovingLeavesNoItems()
    {
        var collection = new Collection("Favorites", 1);
        collection.AddItem(1, DateTimeOffset.UnixEpoch);
        collection.RemoveItem(1);

        collection.Items.Should().BeEmpty();
    }

    [Fact]
    public void ItemsWithTheSameValuesAreEqual()
    {
        var first = new Collection("Favorites", 1);
        var second = new Collection("Other list", 2);
        first.AddItem(5, DateTimeOffset.UnixEpoch);
        second.AddItem(5, DateTimeOffset.UnixEpoch);

        // Two different objects, equal because CollectionItem is a record.
        first.Items.Single().Should().Be(second.Items.Single());
        first.Items.Single().Should().NotBeSameAs(second.Items.Single());
    }
}
