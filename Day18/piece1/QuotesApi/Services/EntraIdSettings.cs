namespace QuotesApi.Services;

public class EntraIdSettings
{
    public const string SectionName = "EntraId";

    // IDs only: a tenant ID, client ID and audience are identifiers, not secrets.
    public string TenantId { get; set; } = string.Empty;

    public string ClientId { get; set; } = string.Empty;

    public string Audience { get; set; } = string.Empty;

    public string Authority => $"https://login.microsoftonline.com/{TenantId}/v2.0";
}
