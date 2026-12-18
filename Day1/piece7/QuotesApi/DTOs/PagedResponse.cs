namespace QuotesApi.DTOs;

// One page of results plus the total count, so clients can work out the number of pages.
public record PagedResponse<T>(
    IReadOnlyList<T> Items,
    int Page,
    int Size,
    int TotalCount);
