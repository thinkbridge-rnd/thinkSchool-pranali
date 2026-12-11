using System.Text.Json.Serialization;

namespace QuotesApi.DTOs;

public class RefreshTokenRequest
{
    [JsonPropertyName("refresh_token")]
    public string RefreshToken { get; set; } = string.Empty;
}
