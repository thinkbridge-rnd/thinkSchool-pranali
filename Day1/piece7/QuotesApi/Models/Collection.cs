namespace QuotesApi.Models;

// Aggregate root: the only way to change a collection and its items.
public class Collection
{
    private const int MinimumNameLength = 3;
    private const int MaximumNameLength = 80;
    private const int MaximumItemCount = 50;

    // Private list, so nobody outside can add or remove items directly.
    private readonly List<CollectionItem> _items = new();

    // Used only by EF Core when loading from the database.
    private Collection()
    {
        Name = string.Empty;
    }

    // Rules: name is 3-80 characters after trimming, owner ID is positive.
    public Collection(string? name, int ownerId)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Collection name is required.");
        }

        var trimmedName = name.Trim();
        if (trimmedName.Length < MinimumNameLength || trimmedName.Length > MaximumNameLength)
        {
            throw new ArgumentException(
                $"Collection name must contain between {MinimumNameLength} and {MaximumNameLength} characters.");
        }

        // OwnerId comes from the request body for now; later it should come from the login token.
        if (ownerId <= 0)
        {
            throw new ArgumentException("Owner ID must be positive.");
        }

        Name = trimmedName;
        OwnerId = ownerId;
    }

    public int Id { get; private set; }

    public string Name { get; private set; }

    public int OwnerId { get; private set; }

    // Goes up on every change; EF uses it to detect two edits at the same time.
    public long Version { get; private set; }

    // Read-only view of the items.
    public IReadOnlyCollection<CollectionItem> Items => _items.AsReadOnly();

    // Rules: no duplicate quote, at most 50 items.
    public void AddItem(int quoteId)
    {
        if (_items.Any(item => item.QuoteId == quoteId))
        {
            throw new InvalidOperationException("The quote is already in this collection.");
        }

        if (_items.Count >= MaximumItemCount)
        {
            throw new InvalidOperationException(
                $"A collection cannot contain more than {MaximumItemCount} items.");
        }

        _items.Add(new CollectionItem(quoteId, DateTimeOffset.UtcNow));
        Version++;
    }

    // Removes the quote from this collection only; the quote itself is not deleted.
    public void RemoveItem(int quoteId)
    {
        var item = _items.FirstOrDefault(item => item.QuoteId == quoteId);
        if (item is null)
        {
            throw new KeyNotFoundException("The quote is not in this collection.");
        }

        _items.Remove(item);
        Version++;
    }
}
