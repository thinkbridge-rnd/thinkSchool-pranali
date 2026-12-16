namespace QuotesApi.Services;

public interface IAuthService
{
    // Returns null when the email or password is wrong.
    Task<TokenResult?> LoginAsync(
        string email, string password, CancellationToken cancellationToken);

    // Returns null when the refresh token is unknown, expired, revoked, or reused.
    Task<TokenResult?> RefreshAsync(
        string refreshToken, CancellationToken cancellationToken);

    Task LogoutAsync(
        string refreshToken, CancellationToken cancellationToken);
}
