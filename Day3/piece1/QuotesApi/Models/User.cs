namespace QuotesApi.Models;

public class User
{
    public int Id { get; set; }

    public string Email { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    public static string NormalizeEmail(string email) =>
        email.Trim().ToLowerInvariant();
}
