namespace QuotesApi.Models;

public class Collection
{
    private const int MinimumNameLength = 3;
    private const int MaximumNameLength = 80;
    private const int MaximumItemCount = 50;

    private readonly List<CollectionItem> _items = new();

    private Collection()
    {
        Name = string.Empty;
    }

    public Collection(string name, int ownerId)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Collection name is required.", nameof(name));
        }

        var trimmedName = name.Trim();
        if (trimmedName.Length < MinimumNameLength || trimmedName.Length > MaximumNameLength)
        {
            throw new ArgumentException(
                $"Collection name must contain between {MinimumNameLength} and {MaximumNameLength} characters.",
                nameof(name));
        }

        // OwnerId comes from the request body for now; later it should come from the login token.
        if (ownerId <= 0)
        {
            throw new ArgumentException("Owner ID must be positive.", nameof(ownerId));
        }

        Name = trimmedName;
        OwnerId = ownerId;
    }

    public int Id { get; private set; }

    public string Name { get; private set; }

    public int OwnerId { get; private set; }

    public long Version { get; private set; }

    public IReadOnlyCollection<CollectionItem> Items => _items.AsReadOnly();

    public void AddItem(int quoteId, DateTimeOffset addedAt)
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

        _items.Add(new CollectionItem(quoteId, addedAt));
        Version++;
    }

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
