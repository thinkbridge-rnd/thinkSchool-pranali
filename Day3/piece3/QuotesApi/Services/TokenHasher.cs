using System.Security.Cryptography;
using System.Text;

namespace QuotesApi.Services;

public static class TokenHasher
{
    // Refresh tokens are random, so a fast SHA-256 is enough; the raw token is never stored.
    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
