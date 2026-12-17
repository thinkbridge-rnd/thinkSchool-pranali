using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;

namespace QuotesApi.Tests;

// Starts the real API in memory, with its own signing key and a throwaway SQLite file.
public sealed class QuotesApiFactory : WebApplicationFactory<Program>
{
    public const string Key = "test-signing-key-that-is-at-least-32-bytes-long!";
    public const string Issuer = "QuotesApi.Tests";
    public const string Audience = "QuotesApi.Tests.Clients";
    public const string SeedEmail = "seed@example.com";
    public const string SeedPassword = "correct-password-for-tests";

    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"quotes-tests-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Set directly on the host so the API's own AddDbContext sees the temp database,
        // not the default quotes.db. Without this, every test class shares one file and the
        // seed user collides when two classes start at the same time.
        builder.UseSetting("ConnectionStrings:DefaultConnection", $"Data Source={_databasePath}");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = $"Data Source={_databasePath}",
                ["Jwt:Key"] = Key,
                ["Jwt:Issuer"] = Issuer,
                ["Jwt:Audience"] = Audience,
                // The app seeds this user at startup, so the login and refresh tests have someone to log in as.
                ["Seed:Email"] = SeedEmail,
                ["Seed:Password"] = SeedPassword
            });
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        SqliteConnection.ClearAllPools();
        foreach (var file in new[] { _databasePath, _databasePath + "-wal", _databasePath + "-shm" })
        {
            if (File.Exists(file))
                File.Delete(file);
        }
    }
}
