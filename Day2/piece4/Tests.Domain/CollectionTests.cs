using FluentAssertions;
using QuotesApi.Models;

namespace Tests.Domain;

public class CollectionTests
{
    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("ab")]
    public void EmptyOrShortNameThrows(string name)
    {
        Action create = () => new Collection(name, 1);

        create.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void NameLongerThan80CharactersThrows()
    {
        var name = new string('a', 81);
        Action create = () => new Collection(name, 1);

        create.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void AddingThe51stItemThrows()
    {
        var collection = new Collection("Favorites", 1);
        foreach (var id in Enumerable.Range(1, 50))
            collection.AddItem(id, DateTimeOffset.UnixEpoch);
        Action add = () => collection.AddItem(51, DateTimeOffset.UnixEpoch);

        add.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void AddingDuplicateQuoteThrows()
    {
        var collection = new Collection("Favorites", 1);
        collection.AddItem(1, DateTimeOffset.UnixEpoch);
        Action add = () => collection.AddItem(1, DateTimeOffset.UnixEpoch);

        add.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void RemovingMissingQuoteThrows()
    {
        var collection = new Collection("Favorites", 1);
        Action remove = () => collection.RemoveItem(1);

        remove.Should().Throw<KeyNotFoundException>();
    }

    [Fact]
    public void AddingThenRemovingLeavesNoItems()
    {
        var collection = new Collection("Favorites", 1);
        collection.AddItem(1, DateTimeOffset.UnixEpoch);
        collection.RemoveItem(1);

        collection.Items.Should().BeEmpty();
    }
}
