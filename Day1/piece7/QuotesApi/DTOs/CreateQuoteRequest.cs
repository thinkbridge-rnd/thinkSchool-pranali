namespace QuotesApi.DTOs;

// Body for POST /api/quotes. The rules are checked in the endpoint.
public class CreateQuoteRequest
{
    public string Author { get; set; } = string.Empty;

    public string Text { get; set; } = string.Empty;
}
