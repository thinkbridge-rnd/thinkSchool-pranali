using QuotesApi.Models;

namespace QuotesApi.Services;

public sealed record TokenResult(string AccessToken, string RefreshToken, int ExpiresIn);

public interface ITokenService
{
    TokenResult CreateTokens(User user);
}
