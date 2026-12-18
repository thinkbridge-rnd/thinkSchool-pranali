using System.ComponentModel.DataAnnotations;

namespace QuotesApi.DTOs;

// Body for POST /api/quotes.
public class CreateQuoteRequest
{
    [Required(ErrorMessage = "Author is required.")]
    [StringLength(100, MinimumLength = 2)]
    public string Author { get; set; } = string.Empty;

    [Required(ErrorMessage = "Quote text is required.")]
    [StringLength(1000, MinimumLength = 3)]
    public string Text { get; set; } = string.Empty;
}
