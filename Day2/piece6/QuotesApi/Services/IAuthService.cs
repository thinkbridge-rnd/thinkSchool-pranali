namespace QuotesApi.Services;

public interface IAuthService
{
    // Returns null when the email or password is wrong.
    Task<TokenResult?> LoginAsync(
        string email, string password, CancellationToken cancellationToken);
}
