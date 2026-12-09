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

    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"quotes-tests-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:DefaultConnection"] = $"Data Source={_databasePath}",
                ["Jwt:Key"] = Key,
                ["Jwt:Issuer"] = Issuer,
                ["Jwt:Audience"] = Audience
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
